using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Bond.BondTrafficControl.Components
{
    /// <summary>
    /// Eén patroonregel, voorbereid om snel te matchen. Syntax (hoofdletterongevoelig):
    ///   regex:^/(wordpress|wp)(/|$)   reguliere expressie
    ///   *.php  of  /wp-*/x?.html     wildcard (* en ?), moet het hele pad/de hele user-agent/het hele domein dekken
    ///   /wp-                         gewone tekst: komt ergens in voor
    ///   voorbeeld.nl                 gewone tekst bij een domeinregel: dat domein en alle subdomeinen (www.voorbeeld.nl)
    /// Lege regels en regels die met # beginnen worden genegeerd.
    /// </summary>
    internal sealed class CompiledPattern
    {
        private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(50);
        private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;

        private readonly string _contains;
        private readonly string _domain;
        private readonly Regex _regex;

        private CompiledPattern(string contains, string domain, Regex regex)
        {
            _contains = contains;
            _domain = domain;
            _regex = regex;
        }

        public static bool IsBlankOrComment(string line)
        {
            var t = (line ?? string.Empty).Trim();
            return t.Length == 0 || t.StartsWith("#", StringComparison.Ordinal);
        }

        /// <summary>Gooit ArgumentException bij een ongeldige reguliere expressie.</summary>
        public static CompiledPattern Parse(string line, bool isHost)
        {
            var t = line.Trim();

            if (t.StartsWith("regex:", StringComparison.OrdinalIgnoreCase))
            {
                var expr = t.Substring(6).Trim();
                if (expr.Length == 0) throw new ArgumentException(Res.Get("Err.EmptyRegex"));
                return new CompiledPattern(null, null, new Regex(expr, Options, RegexTimeout));
            }

            if (t.IndexOf('*') >= 0 || t.IndexOf('?') >= 0)
            {
                var expr = "^" + Regex.Escape(t).Replace(@"\*", ".*").Replace(@"\?", ".") + "$";
                return new CompiledPattern(null, null, new Regex(expr, Options, RegexTimeout));
            }

            if (isHost)
            {
                return new CompiledPattern(null, t.Trim('.').ToLowerInvariant(), null);
            }

            return new CompiledPattern(t, null, null);
        }

        public bool IsMatch(string input)
        {
            if (_contains != null)
            {
                return input.IndexOf(_contains, StringComparison.OrdinalIgnoreCase) >= 0;
            }

            if (_domain != null)
            {
                // Precies dit domein, of een subdomein ervan
                return input.Equals(_domain, StringComparison.OrdinalIgnoreCase)
                    || input.EndsWith("." + _domain, StringComparison.OrdinalIgnoreCase);
            }

            try
            {
                return _regex.IsMatch(input);
            }
            catch (RegexMatchTimeoutException)
            {
                return false;   // liever doorlaten dan de site ophouden
            }
        }
    }

    /// <summary>Wat er van een verzoek wordt getoetst.</summary>
    internal struct RequestInfo
    {
        public string Path;
        public string UserAgent;
        public string Host;

        public RequestInfo(string path, string userAgent, string host)
        {
            Path = path ?? string.Empty;
            UserAgent = userAgent ?? string.Empty;
            Host = host ?? string.Empty;
        }
    }

    internal sealed class CompiledRule
    {
        public string Id;
        public string Name;
        public string Target;
        public int StatusCode;
        public string RedirectUrl;
        public CompiledPattern[] Patterns;
        public CompiledPattern[] Exceptions;

        /// <summary>Domeinen waarop de regel geldt (kleine letters); leeg = alle.</summary>
        public string[] Hosts = new string[0];

        /// <summary>Geldt de regel op dit domein? Precies dit domein of een subdomein ervan.</summary>
        public bool AppliesToHost(string host)
        {
            if (Hosts.Length == 0) return true;
            host = host ?? string.Empty;
            for (var i = 0; i < Hosts.Length; i++)
            {
                if (host.Equals(Hosts[i], StringComparison.OrdinalIgnoreCase)
                    || host.EndsWith("." + Hosts[i], StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public bool IsRedirect
        {
            get { return RedirectUrl != null; }
        }

        public bool IsMatch(RequestInfo request)
        {
            if (!AppliesToHost(request.Host)) return false;

            string input;
            switch (Target)
            {
                case TrafficRule.TargetUserAgent: input = request.UserAgent; break;
                case TrafficRule.TargetHost: input = request.Host; break;
                default: input = request.Path; break;
            }
            if (input.Length == 0 && Target != TrafficRule.TargetUrl) return false;   // geen user-agent/domein: regel slaat niet aan

            var hit = false;
            for (var i = 0; i < Patterns.Length; i++)
            {
                if (Patterns[i].IsMatch(input)) { hit = true; break; }
            }
            if (!hit) return false;

            for (var i = 0; i < Exceptions.Length; i++)
            {
                if (Exceptions[i].IsMatch(input)) return false;
            }
            return true;
        }

        /// <summary>Doeladres voor dit verzoek; {path} wordt vervangen door pad en querystring (zonder de eerste /).</summary>
        public string GetRedirectLocation(string pathAndQuery)
        {
            if (RedirectUrl.IndexOf("{path}", StringComparison.OrdinalIgnoreCase) < 0) return RedirectUrl;
            var rest = (pathAndQuery ?? string.Empty).TrimStart('/');
            return Regex.Replace(RedirectUrl, Regex.Escape("{path}"), rest.Replace("$", "$$"), RegexOptions.IgnoreCase);
        }
    }

    internal static class RuleEngine
    {
        /// <summary>
        /// Zet de ingeschakelde regels om naar hun snelle vorm. Fouten (ongeldige regex, onbekende actie,
        /// ongeldig doeladres) komen in <paramref name="errors"/>; een foute regel wordt overgeslagen.
        /// </summary>
        public static CompiledRule[] Compile(IEnumerable<TrafficRule> rules, List<string> errors)
        {
            var result = new List<CompiledRule>();
            if (rules == null) return result.ToArray();

            foreach (var rule in rules)
            {
                if (rule == null || !rule.Enabled) continue;

                var name = string.IsNullOrWhiteSpace(rule.Name) ? Res.Get("Rule.NoName") : rule.Name.Trim();
                var ruleErrors = new List<string>();
                var target = rule.Target == TrafficRule.TargetUserAgent || rule.Target == TrafficRule.TargetHost
                    ? rule.Target : TrafficRule.TargetUrl;
                var isHost = target == TrafficRule.TargetHost;

                var compiled = new CompiledRule
                {
                    Id = rule.Id,
                    Name = name,
                    Target = target,
                    Patterns = ParseLines(rule.Patterns, isHost, name, Res.Get("Kind.Pattern"), ruleErrors),
                    Exceptions = ParseLines(rule.Exceptions, isHost, name, Res.Get("Kind.Exception"), ruleErrors),
                    Hosts = isHost ? new string[0] : ParseHosts(rule.Hosts, name, ruleErrors)
                };

                int code;
                if (!int.TryParse(rule.Action, out code) || (code != 301 && code != 302 && code != 403 && code != 404 && code != 410))
                {
                    ruleErrors.Add(Res.Format("Err.UnknownAction", name, rule.Action));
                }
                compiled.StatusCode = code;

                if (TrafficRule.IsRedirect(rule.Action))
                {
                    var url = (rule.RedirectUrl ?? string.Empty).Trim();
                    if (target == TrafficRule.TargetUserAgent)
                    {
                        ruleErrors.Add(Res.Format("Err.RedirectNotForUserAgent", name));
                    }
                    else if (!IsValidRedirectTarget(url, allowRelative: !isHost))
                    {
                        ruleErrors.Add(Res.Format(isHost ? "Err.RedirectTargetHost" : "Err.RedirectTargetUrl", name));
                    }
                    else
                    {
                        compiled.RedirectUrl = url;
                    }
                }

                if (compiled.Patterns.Length == 0 && ruleErrors.Count == 0)
                {
                    ruleErrors.Add(Res.Format("Err.NoPatterns", name));
                }

                // Geen lus: het doeladres mag niet zelf weer door deze regel worden doorgestuurd
                if (compiled.RedirectUrl != null && ruleErrors.Count == 0)
                {
                    string loopTarget;
                    if (WouldLoop(compiled, out loopTarget))
                    {
                        ruleErrors.Add(Res.Format("Err.Loop", name, loopTarget));
                    }
                }

                if (ruleErrors.Count > 0)
                {
                    errors.AddRange(ruleErrors);
                    continue;
                }

                result.Add(compiled);
            }

            return result.ToArray();
        }

        /// <summary>Volledig http(s)-adres, of (alleen bij adresregels) een adres op deze site dat met / begint.</summary>
        private static bool IsValidRedirectTarget(string url, bool allowRelative)
        {
            var test = url.Replace("{path}", string.Empty);
            if (allowRelative && test.StartsWith("/", StringComparison.Ordinal) && !test.StartsWith("//", StringComparison.Ordinal))
            {
                return true;
            }

            Uri location;
            return Uri.TryCreate(test, UriKind.Absolute, out location)
                && (location.Scheme == Uri.UriSchemeHttp || location.Scheme == Uri.UriSchemeHttps);
        }

        /// <summary>
        /// Zou het doeladres zelf weer onder de regel vallen? Bij een domeinregel wordt het doeldomein getoetst.
        /// Bij een adresregel alleen als het doel een adres op deze site is (/pagina); een volledig adres op
        /// het eigen domein controleert <see cref="SafetyCheck"/>, die dat domein kent.
        /// </summary>
        internal static bool WouldLoop(CompiledRule rule, out string loopTarget)
        {
            return WouldLoop(rule, null, out loopTarget);
        }

        /// <param name="ownHost">Domein van deze site; een volledig doeladres op dit domein wordt ook getoetst.</param>
        internal static bool WouldLoop(CompiledRule rule, string ownHost, out string loopTarget)
        {
            var relative = true;
            var url = rule.RedirectUrl.Replace("{path}", string.Empty);
            string host = string.Empty, path;

            Uri absolute;
            if (Uri.TryCreate(url, UriKind.Absolute, out absolute))
            {
                host = absolute.Host;
                path = Uri.UnescapeDataString(absolute.AbsolutePath);
                relative = false;
            }
            else
            {
                var cut = url.IndexOfAny(new[] { '?', '#' });
                path = cut >= 0 ? url.Substring(0, cut) : url;
            }

            loopTarget = rule.Target == TrafficRule.TargetHost ? host : path;

            if (rule.Target == TrafficRule.TargetUrl)
            {
                if (relative)
                {
                    // Zelfde domein als het verzoek: een van de domeinen van de regel, of (zonder domeinen) deze site
                    host = rule.Hosts.Length > 0 ? rule.Hosts[0] : (ownHost ?? string.Empty);
                }
                else
                {
                    // Volledig adres: alleen een lus als het doel op een domein ligt waar deze regel geldt
                    var own = string.Equals(host, ownHost, StringComparison.OrdinalIgnoreCase)
                        || (rule.Hosts.Length > 0 && rule.AppliesToHost(host));
                    if (!own) return false;
                }
            }

            return rule.IsMatch(new RequestInfo(path, string.Empty, host));
        }

        /// <summary>Eerste regel die aanslaat (volgorde = volgorde in de lijst), of null.</summary>
        public static CompiledRule FindMatch(CompiledRule[] rules, RequestInfo request)
        {
            for (var i = 0; i < rules.Length; i++)
            {
                if (rules[i].IsMatch(request)) return rules[i];
            }
            return null;
        }

        /// <summary>Domeinen bij "Alleen voor domeinen": alleen gewone domeinnamen, zonder wildcard, pad of http://.</summary>
        private static string[] ParseHosts(List<string> lines, string ruleName, List<string> errors)
        {
            var result = new List<string>();
            if (lines == null) return result.ToArray();

            foreach (var raw in lines)
            {
                if (CompiledPattern.IsBlankOrComment(raw)) continue;
                var line = raw.Trim().Trim('.').ToLowerInvariant();
                if (line.IndexOfAny(new[] { '/', ':', '*', '?', ' ', '(', '|', '^', '$' }) >= 0 || line.IndexOf('.') < 0 && line != "localhost")
                {
                    errors.Add(Res.Format("Err.NotADomainHosts", ruleName, raw.Trim()));
                    continue;
                }
                if (!result.Contains(line)) result.Add(line);
            }
            return result.ToArray();
        }

        private static CompiledPattern[] ParseLines(List<string> lines, bool isHost, string ruleName, string kind, List<string> errors)
        {
            var result = new List<CompiledPattern>();
            if (lines == null) return result.ToArray();

            for (var i = 0; i < lines.Count; i++)
            {
                if (CompiledPattern.IsBlankOrComment(lines[i])) continue;

                var line = lines[i].Trim();
                if (isHost && !line.StartsWith("regex:", StringComparison.OrdinalIgnoreCase)
                    && (line.IndexOf('/') >= 0 || line.IndexOf(':') >= 0))
                {
                    errors.Add(Res.Format("Err.NotADomain", ruleName, line));
                    continue;
                }

                try
                {
                    result.Add(CompiledPattern.Parse(lines[i], isHost));
                }
                catch (ArgumentException ex)
                {
                    errors.Add(Res.Format("Err.InvalidPattern", ruleName, kind, lines[i].Trim(), ex.Message));
                }
            }
            return result.ToArray();
        }
    }
}
