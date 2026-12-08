using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Hosting;
using DotNetNuke.Instrumentation;

namespace Bond.BondTrafficControl.Components
{
    /// <summary>
    /// Logboek van alle tegengehouden en doorgestuurde verzoeken, in dezelfde opzet als DNN's eigen log:
    ///   ~/Portals/_default/Logs/BondTrafficControl/traffic20261208.resources
    ///   2026-12-08 13:20:01.123 +01:00 [INF] 404 | Niet-ondersteunde extensies | 85.144.12.0 | site.nl | GET /test.php | Mozilla/5.0 ...
    /// De extensie .resources zorgt dat IIS de bestanden nooit uitlevert.
    ///
    /// Bewust zonder Serilog of andere afhankelijkheden: regels gaan in een begrensde wachtrij en worden elke
    /// 5 seconden (en bij het stoppen van de site) in één keer weggeschreven, zodat een verzoek nooit op de schijf
    /// hoeft te wachten. De laatste 30 dagen worden bewaard, hooguit 50 MB per dag.
    /// </summary>
    internal static class RequestLog
    {
        private static readonly ILog Logger = LoggerSource.Instance.GetLogger(typeof(RequestLog));

        private const string FilePrefix = "traffic";
        private const string FileExtension = ".resources";
        private const int FlushIntervalMs = 5000;
        private const int MaxQueueLength = 20000;
        private const int RetainedDays = 30;
        private const long MaxFileBytes = 50L * 1024 * 1024;

        private static readonly ConcurrentQueue<Entry> Queue = new ConcurrentQueue<Entry>();
        private static readonly object FlushLock = new object();
        private static readonly object StartLock = new object();
        private static int _queueLength;
        private static long _dropped;
        private static Timer _timer;
        private static DateTime _lastCleanup = DateTime.MinValue;

        private struct Entry
        {
            public DateTimeOffset Time;
            public string Line;
        }

        private static string Folder
        {
            get { return HostingEnvironment.MapPath("~/Portals/_default/Logs/BondTrafficControl"); }
        }

        public static void Write(CompiledRule rule, string ip, string host, string method, string pathAndQuery, string userAgent, string redirectLocation, bool fullIp)
        {
            if (Interlocked.Increment(ref _queueLength) > MaxQueueLength)
            {
                Interlocked.Decrement(ref _queueLength);
                Interlocked.Increment(ref _dropped);
                return;
            }

            var now = DateTimeOffset.Now;
            var sb = new StringBuilder(256);
            sb.Append(now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture))
              .Append(" [INF] ").Append(rule.StatusCode)
              .Append(" | ").Append(Clean(rule.Name))
              .Append(" | ").Append(Clean(fullIp ? ip : MaskIp(ip)))
              .Append(" | ").Append(Clean(host))
              .Append(" | ").Append(Clean(method)).Append(' ').Append(Clean(pathAndQuery))
              .Append(" | ").Append(Clean(userAgent));
            if (!string.IsNullOrEmpty(redirectLocation))
            {
                sb.Append(" | -> ").Append(Clean(redirectLocation));
            }

            Queue.Enqueue(new Entry { Time = now, Line = sb.ToString() });
            EnsureStarted();
        }

        /// <summary>IPv4: laatste deel op 0 (85.144.12.0). IPv6: alleen de eerste 48 bits (2a02:a45:1234::).</summary>
        public static string MaskIp(string ip)
        {
            IPAddress address;
            if (string.IsNullOrEmpty(ip) || !IPAddress.TryParse(ip, out address)) return string.Empty;

            if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
            var bytes = address.GetAddressBytes();
            var keep = bytes.Length == 4 ? 3 : 6;
            for (var i = keep; i < bytes.Length; i++) bytes[i] = 0;
            return new IPAddress(bytes).ToString();
        }

        /// <summary>Schrijft de wachtrij weg. Gooit nooit een fout (draait ook in een timer, waar dat de app pool zou laten crashen).</summary>
        public static void Flush()
        {
            if (!Monitor.TryEnter(FlushLock)) return;
            try
            {
                // Groeperen per dag, zodat regels rond middernacht in het juiste bestand komen
                var byDay = new Dictionary<string, StringBuilder>();
                Entry entry;
                while (Queue.TryDequeue(out entry))
                {
                    Interlocked.Decrement(ref _queueLength);
                    var day = entry.Time.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                    StringBuilder sb;
                    if (!byDay.TryGetValue(day, out sb)) byDay[day] = sb = new StringBuilder();
                    sb.Append(entry.Line).Append("\r\n");
                }

                if (byDay.Count > 0)
                {
                    Directory.CreateDirectory(Folder);
                    foreach (var day in byDay)
                    {
                        Append(Path.Combine(Folder, FilePrefix + day.Key + FileExtension), day.Value.ToString());
                    }
                }

                var dropped = Interlocked.Exchange(ref _dropped, 0);
                if (dropped > 0)
                {
                    Logger.Warn("BondTrafficControl: skipped " + dropped + " log lines because the queue was full.");
                }

                if (DateTime.Now - _lastCleanup > TimeSpan.FromHours(6))
                {
                    _lastCleanup = DateTime.Now;
                    DeleteOldFiles();
                }
            }
            catch (Exception ex)
            {
                try { Logger.Error("BondTrafficControl: the log file could not be written.", ex); } catch { }
            }
            finally
            {
                Monitor.Exit(FlushLock);
            }
        }

        private static void Append(string file, string text)
        {
            if (File.Exists(file) && new FileInfo(file).Length >= MaxFileBytes) return;   // dag is vol: liever stoppen dan de schijf vullen

            // FileShare.ReadWrite: het bestand blijft leesbaar, en bij een recycle kan het nieuwe proces ook schrijven
            using (var stream = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(text);
            }
        }

        private static void DeleteOldFiles()
        {
            if (!Directory.Exists(Folder)) return;

            var oldest = DateTime.Today.AddDays(-(RetainedDays - 1)).ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            var files = Directory.GetFiles(Folder, FilePrefix + "????????" + FileExtension)
                .Where(f => string.CompareOrdinal(Path.GetFileName(f).Substring(FilePrefix.Length, 8), oldest) < 0);

            foreach (var file in files)
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception ex)
                {
                    Logger.Warn("BondTrafficControl: old log file " + Path.GetFileName(file) + " could not be deleted.", ex);
                }
            }
        }

        private static void EnsureStarted()
        {
            if (_timer != null) return;
            lock (StartLock)
            {
                if (_timer != null) return;
                _timer = new Timer(_ => Flush(), null, FlushIntervalMs, FlushIntervalMs);

                // Bij het stoppen van de site de wachtrij nog wegschrijven
                AppDomain.CurrentDomain.DomainUnload += (s, a) => Flush();
            }
        }

        /// <summary>Regeleinden zouden een logregel splitsen; | is het scheidingsteken; lange waarden worden ingekort.</summary>
        private static string Clean(string value)
        {
            if (string.IsNullOrEmpty(value)) return "-";
            var sb = new StringBuilder(Math.Min(value.Length, 1000));
            foreach (var c in value)
            {
                if (sb.Length >= 1000) { sb.Append('…'); break; }
                sb.Append(c == '\t' || c == '\r' || c == '\n' || c == '|' ? ' ' : c);
            }
            return sb.ToString();
        }
    }
}
