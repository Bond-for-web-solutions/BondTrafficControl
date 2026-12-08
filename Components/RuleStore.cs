using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Hosting;
using System.Web.Script.Serialization;
using DotNetNuke.Instrumentation;

namespace Bond.BondTrafficControl.Components
{
    /// <summary>
    /// Regels en statistiek voor de hele installatie.
    ///   ~/Portals/_default/BondTrafficControl/rules.json.resources   de regels (bewerkt via het beheerscherm)
    ///   ~/Portals/_default/BondTrafficControl/stats.json.resources   tellers per regel
    /// Portals/_default is de plek voor gegevens van de hele installatie (en wordt in een web farm gedeeld).
    /// De extensie .resources zorgt dat IIS de bestanden nooit uitlevert, net als bij DNN's eigen logs daar.
    /// Bestanden uit de vorige locatie (~/App_Data/BondTrafficControl) worden bij het laden verplaatst.
    /// De regels staan in gecompileerde vorm in het geheugen; per request wordt niets van schijf gelezen.
    /// Wordt het regelbestand buiten het beheerscherm om gewijzigd, dan wordt dat binnen 30 seconden opgepikt.
    /// </summary>
    public static class RuleStore
    {
        private static readonly ILog Logger = LoggerSource.Instance.GetLogger(typeof(RuleStore));
        private static readonly object SyncRoot = new object();

        private const int FileCheckIntervalMs = 30000;
        private const int StatsFlushIntervalMs = 60000;

        private static volatile CompiledRule[] _active = new CompiledRule[0];
        private static List<TrafficRule> _rules = new List<TrafficRule>();
        private static volatile TrafficSettings _settings = new TrafficSettings();
        private static bool _loaded;
        private static DateTime _rulesFileTimeUtc;
        private static int _lastFileCheck;

        private static readonly ConcurrentDictionary<string, RuleCounter> Counters = new ConcurrentDictionary<string, RuleCounter>();
        private static int _statsDirty;
        private static Timer _statsTimer;

        internal static string DataFolder
        {
            get { return HostingEnvironment.MapPath("~/Portals/_default/BondTrafficControl"); }
        }

        private static string Folder
        {
            get { return DataFolder; }
        }

        private static string LegacyFolder
        {
            get { return HostingEnvironment.MapPath("~/App_Data/BondTrafficControl"); }
        }

        private static string RulesFile { get { return Path.Combine(Folder, "rules.json.resources"); } }
        private static string StatsFile { get { return Path.Combine(Folder, "stats.json.resources"); } }

        // ------------------------------------------------------------------
        // Voor de HttpModule (elk request)
        // ------------------------------------------------------------------

        internal static CompiledRule[] GetActiveRules()
        {
            if (!_loaded)
            {
                EnsureLoaded();
            }
            else if (unchecked(Environment.TickCount - _lastFileCheck) > FileCheckIntervalMs)
            {
                CheckForExternalChange();
            }
            return _active;
        }

        /// <summary>Huidige instellingen (niet aanpassen; het is de gedeelde instantie).</summary>
        internal static TrafficSettings GetSettings()
        {
            if (!_loaded) EnsureLoaded();
            return _settings;
        }

        internal static void RecordHit(string ruleId)
        {
            if (string.IsNullOrEmpty(ruleId)) return;

            var counter = Counters.GetOrAdd(ruleId, _ => new RuleCounter());
            Interlocked.Increment(ref counter.Hits);
            Interlocked.Exchange(ref counter.LastHitTicks, DateTime.UtcNow.Ticks);

            Interlocked.Exchange(ref _statsDirty, 1);
            EnsureStatsTimer();
        }

        // ------------------------------------------------------------------
        // Voor het beheerscherm
        // ------------------------------------------------------------------

        public static List<TrafficRule> GetRules()
        {
            EnsureLoaded();
            lock (SyncRoot)
            {
                return Clone(_rules);
            }
        }

        public static Dictionary<string, RuleStatInfo> GetStats()
        {
            EnsureLoaded();
            return Counters.ToDictionary(kv => kv.Key, kv => kv.Value.ToInfo());
        }

        /// <summary>
        /// Valideert en slaat op. Geeft de fouten terug; bij fouten wordt niets opgeslagen.
        /// </summary>
        /// <param name="current">Pagina, user-agent en domein van de beheerder die opslaat (voor het vangnet).</param>
        internal static List<string> Save(List<TrafficRule> rules, TrafficSettings settings, RequestInfo current)
        {
            settings = (settings ?? new TrafficSettings()).Normalized();
            bool migrated;
            rules = Normalize(rules, out migrated);

            var errors = new List<string>();
            var compiled = RuleEngine.Compile(rules, errors);
            if (errors.Count > 0) return errors;

            errors.AddRange(SafetyCheck.Check(compiled, current));
            if (errors.Count > 0) return errors;

            lock (SyncRoot)
            {
                WriteJson(RulesFile, new TrafficRuleSet { Settings = settings, Rules = rules });
                _rules = rules;
                _settings = settings;
                _active = compiled;
                _rulesFileTimeUtc = File.GetLastWriteTimeUtc(RulesFile);
                _lastFileCheck = Environment.TickCount;
            }

            // Tellers van verwijderde regels opruimen
            var ids = new HashSet<string>(rules.Select(r => r.Id));
            foreach (var id in Counters.Keys.Where(k => !ids.Contains(k)).ToList())
            {
                RuleCounter removed;
                Counters.TryRemove(id, out removed);
            }
            FlushStats(force: true);

            return errors;
        }

        /// <summary>Welke regel zou dit verzoek tegenhouden? Toetst de meegegeven (nog niet opgeslagen) regels.</summary>
        /// <param name="url">Volledig adres (https://domein/pad) of alleen een pad.</param>
        /// <param name="defaultHost">Domein om mee te toetsen als <paramref name="url"/> geen domein bevat.</param>
        public static TestResult Test(List<TrafficRule> rules, string url, string userAgent, string defaultHost)
        {
            bool migrated;
            var errors = new List<string>();
            var compiled = RuleEngine.Compile(Normalize(rules, out migrated), errors);

            string host, pathAndQuery;
            var path = SplitUrl(url, defaultHost, out host, out pathAndQuery);
            var hit = RuleEngine.FindMatch(compiled, new RequestInfo(path, userAgent, host));

            return new TestResult
            {
                Path = path,
                Host = host,
                Matched = hit != null,
                RuleId = hit != null ? hit.Id : null,
                RuleName = hit != null ? hit.Name : null,
                Action = hit != null ? hit.StatusCode.ToString() : null,
                RedirectLocation = hit != null && hit.IsRedirect ? hit.GetRedirectLocation(pathAndQuery) : null,
                Errors = errors
            };
        }

        public static void ResetStats()
        {
            Counters.Clear();
            FlushStats(force: true);
        }

        // ------------------------------------------------------------------
        // Laden en bewaren
        // ------------------------------------------------------------------

        private static void EnsureLoaded()
        {
            if (_loaded) return;
            lock (SyncRoot)
            {
                if (_loaded) return;
                try
                {
                    Directory.CreateDirectory(Folder);
                    MoveFromLegacyFolder();

                    if (!File.Exists(RulesFile))
                    {
                        WriteJson(RulesFile, new TrafficRuleSet { Rules = DefaultRules.Create() });
                    }

                    LoadRulesFile();
                    LoadStatsFile();
                }
                catch (Exception ex)
                {
                    Logger.Error("BondTrafficControl: rules could not be loaded; nothing is blocked.", ex);
                }
                finally
                {
                    _lastFileCheck = Environment.TickCount;
                    _loaded = true;
                }
            }
        }

        /// <summary>Verplaatst rules.json en stats.json uit ~/App_Data/BondTrafficControl (versie 01.01.x) naar de nieuwe plek.</summary>
        private static void MoveFromLegacyFolder()
        {
            try
            {
                var legacy = LegacyFolder;
                if (!Directory.Exists(legacy)) return;

                MoveIfMissing(Path.Combine(legacy, "rules.json"), RulesFile);
                MoveIfMissing(Path.Combine(legacy, "stats.json"), StatsFile);

                if (!Directory.EnumerateFileSystemEntries(legacy).Any()) Directory.Delete(legacy);
            }
            catch (Exception ex)
            {
                Logger.Warn("BondTrafficControl: files in App_Data/BondTrafficControl could not be moved.", ex);
            }
        }

        private static void MoveIfMissing(string from, string to)
        {
            if (!File.Exists(from)) return;
            if (File.Exists(to))
            {
                File.Delete(from);   // nieuwe plek is al in gebruik: die is leidend
                return;
            }
            File.Move(from, to);
            Logger.Info("BondTrafficControl: moved " + from + " to " + to + ".");
        }

        private static void CheckForExternalChange()
        {
            if (!Monitor.TryEnter(SyncRoot)) return;   // een ander request kijkt al
            try
            {
                _lastFileCheck = Environment.TickCount;
                if (File.Exists(RulesFile) && File.GetLastWriteTimeUtc(RulesFile) != _rulesFileTimeUtc)
                {
                    LoadRulesFile();
                }
            }
            catch (Exception ex)
            {
                Logger.Error("BondTrafficControl: the changed rules file could not be read; the previous rules stay active.", ex);
            }
            finally
            {
                Monitor.Exit(SyncRoot);
            }
        }

        /// <summary>Aanroepen binnen de lock.</summary>
        private static void LoadRulesFile()
        {
            var set = new JavaScriptSerializer().Deserialize<TrafficRuleSet>(File.ReadAllText(RulesFile)) ?? new TrafficRuleSet();

            bool migrated;
            var rules = Normalize(set.Rules, out migrated);
            if (migrated)
            {
                // Vervallen instellingen (zoals "verbinding verbreken") zijn omgezet: meteen bijwerken in het bestand
                WriteJson(RulesFile, new TrafficRuleSet { Settings = (set.Settings ?? new TrafficSettings()).Normalized(), Rules = rules });
                Logger.Info("BondTrafficControl: rules file updated (the obsolete action Abort was replaced by 404).");
            }
            var fileTime = File.GetLastWriteTimeUtc(RulesFile);

            // Ook bij het laden het vangnet toepassen: het regelbestand kan buiten het beheerscherm om zijn aangepast
            var errors = new List<string>();
            var compiled = SafetyCheck.RemoveUnsafe(RuleEngine.Compile(rules, errors), errors);
            foreach (var error in errors)
            {
                Logger.Warn("BondTrafficControl: " + error + " (rule skipped)");
            }

            _rules = rules;
            _settings = (set.Settings ?? new TrafficSettings()).Normalized();
            _active = compiled;
            _rulesFileTimeUtc = fileTime;
        }

        private static void LoadStatsFile()
        {
            if (!File.Exists(StatsFile)) return;
            try
            {
                var stats = new JavaScriptSerializer().Deserialize<Dictionary<string, RuleStatInfo>>(File.ReadAllText(StatsFile));
                if (stats == null) return;
                foreach (var kv in stats)
                {
                    Counters[kv.Key] = RuleCounter.FromInfo(kv.Value);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn("BondTrafficControl: the counters file could not be read; counters start again.", ex);
            }
        }

        private static void EnsureStatsTimer()
        {
            if (_statsTimer != null) return;
            lock (SyncRoot)
            {
                if (_statsTimer == null)
                {
                    _statsTimer = new Timer(_ => FlushStats(force: false), null, StatsFlushIntervalMs, StatsFlushIntervalMs);
                }
            }
        }

        private static void FlushStats(bool force)
        {
            if (Interlocked.Exchange(ref _statsDirty, 0) == 0 && !force) return;
            try
            {
                var snapshot = Counters.ToDictionary(kv => kv.Key, kv => kv.Value.ToInfo());
                lock (SyncRoot)
                {
                    WriteJson(StatsFile, snapshot);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn("BondTrafficControl: the counters file could not be written.", ex);
            }
        }

        /// <summary>Schrijft eerst naar een tijdelijk bestand, zodat een half geschreven bestand nooit gelezen wordt.</summary>
        private static void WriteJson(string file, object value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var temp = file + ".tmp";
            File.WriteAllText(temp, new JavaScriptSerializer().Serialize(value));
            if (File.Exists(file))
            {
                File.Replace(temp, file, null);
            }
            else
            {
                File.Move(temp, file);
            }
        }

        // ------------------------------------------------------------------
        // Hulpfuncties
        // ------------------------------------------------------------------

        /// <param name="migrated">True als er vervallen instellingen zijn omgezet.</param>
        private static List<TrafficRule> Normalize(List<TrafficRule> rules, out bool migrated)
        {
            migrated = false;
            var result = new List<TrafficRule>();
            if (rules == null) return result;

            var seen = new HashSet<string>();
            foreach (var r in rules)
            {
                if (r == null) continue;
                var id = string.IsNullOrWhiteSpace(r.Id) || seen.Contains(r.Id) ? Guid.NewGuid().ToString("N") : r.Id.Trim();
                seen.Add(id);

                var action = string.IsNullOrWhiteSpace(r.Action) ? TrafficRule.Action404 : r.Action.Trim();
                if (string.Equals(action, TrafficRule.ActionAbortObsolete, StringComparison.OrdinalIgnoreCase))
                {
                    action = TrafficRule.Action404;
                    migrated = true;
                }

                var target = TrafficRule.TargetUrl;
                if (string.Equals(r.Target, TrafficRule.TargetUserAgent, StringComparison.OrdinalIgnoreCase)) target = TrafficRule.TargetUserAgent;
                if (string.Equals(r.Target, TrafficRule.TargetHost, StringComparison.OrdinalIgnoreCase)) target = TrafficRule.TargetHost;

                result.Add(new TrafficRule
                {
                    Id = id,
                    Name = (r.Name ?? string.Empty).Trim(),
                    Enabled = r.Enabled,
                    Target = target,
                    Action = action,
                    RedirectUrl = TrafficRule.IsRedirect(action) ? (r.RedirectUrl ?? string.Empty).Trim() : null,
                    Patterns = CleanLines(r.Patterns),
                    Exceptions = CleanLines(r.Exceptions),
                    Hosts = target == TrafficRule.TargetHost ? new List<string>() : CleanLines(r.Hosts)
                });
            }
            return result;
        }

        private static List<string> CleanLines(List<string> lines)
        {
            return (lines ?? new List<string>())
                .Where(l => l != null)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToList();
        }

        private static List<TrafficRule> Clone(List<TrafficRule> rules)
        {
            return rules.Select(r => new TrafficRule
            {
                Id = r.Id,
                Name = r.Name,
                Enabled = r.Enabled,
                Target = r.Target,
                Action = r.Action,
                RedirectUrl = r.RedirectUrl,
                Patterns = new List<string>(r.Patterns),
                Exceptions = new List<string>(r.Exceptions),
                Hosts = new List<string>(r.Hosts ?? new List<string>())
            }).ToList();
        }

        /// <summary>
        /// "https://site.nl/wp-login.php?x=1" wordt pad "/wp-login.php" en domein "site.nl".
        /// Bij alleen een pad ("/wp-login.php?x=1", "site.nl/pad" wordt ook als domein herkend) geldt <paramref name="defaultHost"/>.
        /// </summary>
        private static string SplitUrl(string url, string defaultHost, out string host, out string pathAndQuery)
        {
            url = (url ?? string.Empty).Trim();
            host = (defaultHost ?? string.Empty).Trim().ToLowerInvariant();

            // "rotaryvlaardingen.nl/x" zonder http:// ook als domein herkennen
            if (url.Length > 0 && !url.StartsWith("/", StringComparison.Ordinal) && url.IndexOf("://", StringComparison.Ordinal) < 0)
            {
                var firstPart = url.Split('/', '?', '#')[0];
                if (firstPart.IndexOf('.') > 0) url = "http://" + url;
            }

            Uri absolute;
            if (Uri.TryCreate(url, UriKind.Absolute, out absolute) && (absolute.Scheme == Uri.UriSchemeHttp || absolute.Scheme == Uri.UriSchemeHttps))
            {
                host = absolute.Host.ToLowerInvariant();
                pathAndQuery = absolute.PathAndQuery;
                return Uri.UnescapeDataString(absolute.AbsolutePath);
            }

            var hash = url.IndexOf('#');
            if (hash >= 0) url = url.Substring(0, hash);
            if (!url.StartsWith("/", StringComparison.Ordinal)) url = "/" + url;
            pathAndQuery = url;

            var query = url.IndexOf('?');
            return Uri.UnescapeDataString(query >= 0 ? url.Substring(0, query) : url);
        }

        private sealed class RuleCounter
        {
            public long Hits;
            public long LastHitTicks;

            public RuleStatInfo ToInfo()
            {
                var ticks = Interlocked.Read(ref LastHitTicks);
                return new RuleStatInfo
                {
                    Hits = Interlocked.Read(ref Hits),
                    LastHitUtc = ticks == 0 ? null : new DateTime(ticks, DateTimeKind.Utc).ToString("o")
                };
            }

            public static RuleCounter FromInfo(RuleStatInfo info)
            {
                var counter = new RuleCounter { Hits = info == null ? 0 : info.Hits };
                DateTime last;
                if (info != null && DateTime.TryParse(info.LastHitUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out last))
                {
                    counter.LastHitTicks = last.ToUniversalTime().Ticks;
                }
                return counter;
            }
        }
    }

    public class TestResult
    {
        public string Path { get; set; }
        public string Host { get; set; }

        /// <summary>True als een regel aanslaat (tegenhouden of doorsturen).</summary>
        public bool Matched { get; set; }
        public string RedirectLocation { get; set; }
        public string RuleId { get; set; }
        public string RuleName { get; set; }
        public string Action { get; set; }
        public List<string> Errors { get; set; }
    }
}
