using System.Collections.Generic;
using System.Linq;

namespace Bond.BondTrafficControl.Components
{
    /// <summary>
    /// Vangnet tegen vergissingen: regels die gewone pagina's, bestanden van de site, het inloggen,
    /// dit beheerscherm of gewone browsers en zoekmachines zouden blokkeren, worden niet opgeslagen
    /// en, als ze toch in het regelbestand staan, niet uitgevoerd.
    /// </summary>
    internal static class SafetyCheck
    {
        private const string BrowserUserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

        /// <summary>Adressen die een gewone DNN-site nodig heeft. Een regel mag geen van deze raken.</summary>
        private static readonly string[] ProtectedPaths =
        {
            // Pagina's, ook met taal ervoor en dieper in de site
            "/",
            "/Default.aspx",
            "/Home",
            "/contact",
            "/over-ons/team",
            "/nl",
            "/nl/",
            "/nl/home",
            "/nl/contact",
            "/en",
            "/en/home",
            "/de/kontakt",
            "/fr/accueil",

            // Inloggen en beheer
            "/Login",
            "/Login.aspx",
            "/Admin",
            "/Register",
            "/Logoff.aspx",
            "/KeepAlive.aspx",
            "/ErrorPage.aspx",

            // Bestanden van de site
            "/favicon.ico",
            "/robots.txt",
            "/sitemap.aspx",
            "/sitemap.xml",
            "/Portals/0/Images/logo.png",
            "/Portals/0/Images/foto.jpg",
            "/Portals/0/Images/icoon.svg",
            "/Portals/0/Images/banner.webp",
            "/Portals/0/Documents/brochure.pdf",
            "/Portals/0/portal.css",
            "/Portals/_default/Skins/Xcillion/skin.css",
            "/Portals/_default/Skins/Xcillion/js/scripts.js",
            "/Portals/_default/Containers/Xcillion/container.css",
            "/Resources/Shared/scripts/jquery/jquery.min.js",
            "/Resources/Libraries/jQuery/03_07_01/jquery.js",
            "/Resources/Shared/fonts/fontawesome-webfont.woff2",
            "/DependencyHandler.axd/abc123/1/css",
            "/DependencyHandler.axd/abc123/1/js",
            "/WebResource.axd",
            "/ScriptResource.axd",
            "/LinkClick.aspx",
            "/ImageHandler.ashx",
            "/DesktopModules/HTML/module.css",
            "/DesktopModules/BondTrafficControl/js/view.js",

            // API's van DNN en modules
            "/API/BondTrafficControl/Rules/Get",
            "/API/InternalServices/ControlBar/GetPortalDetails",
            "/API/PersonaBar/Security/GetBasicLoginSettings",
            "/API/MyModule/Items/Get"
        };

        private static readonly string[] ProtectedUserAgents =
        {
            BrowserUserAgent,
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 Edg/131.0.0.0",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:133.0) Gecko/20100101 Firefox/133.0",
            "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Safari/605.1.15",
            "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1",
            "Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36",
            "Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)",
            "Mozilla/5.0 (Linux; Android 6.0.1; Nexus 5X Build/MMB29P) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)",
            "Mozilla/5.0 (compatible; bingbot/2.0; +http://www.bing.com/bingbot.htm)"
        };

        /// <summary>
        /// Gangbare domeinen. Een domeinregel moet een specifiek domein noemen; "*.nl" of "*" raakt deze en wordt geweigerd.
        /// </summary>
        private static readonly string[] ProtectedHosts =
        {
            "voorbeeld.nl",
            "www.voorbeeld.nl",
            "www.example.com",
            "shop.example.co.uk",
            "localhost"
        };

        private const string NeutralHost = "www.voorbeeld.nl";

        /// <summary>
        /// Meldingen voor alle regels die iets beschermds zouden blokkeren of doorsturen (één melding per regel).
        /// </summary>
        /// <param name="current">Het verzoek van de beheerder die opslaat: pagina met het beheerscherm,
        /// user-agent en domein. Velden mogen leeg zijn.</param>
        public static List<string> Check(CompiledRule[] rules, RequestInfo current)
        {
            var errors = new List<string>();
            foreach (var rule in rules)
            {
                var problem = FindProblem(rule, current);
                if (problem != null) errors.Add(problem);
            }
            return errors;
        }

        /// <summary>
        /// Laat alleen de veilige regels over; voor elke weggelaten regel komt er een melding in <paramref name="problems"/>.
        /// Gebruikt bij het laden van het regelbestand, voor als het bestand buiten het beheerscherm om is gewijzigd.
        /// </summary>
        public static CompiledRule[] RemoveUnsafe(CompiledRule[] rules, List<string> problems)
        {
            return rules.Where(rule =>
            {
                var problem = FindProblem(rule, new RequestInfo(null, null, null));
                if (problem == null) return true;
                problems.Add(problem);
                return false;
            }).ToArray();
        }

        /// <summary>
        /// Een regel wordt los getoetst: of hij aanslaat hangt niet af van de andere regels,
        /// alleen welke regel als eerste aanslaat.
        /// </summary>
        private static string FindProblem(CompiledRule rule, RequestInfo current)
        {
            // Sleutels per soort: ...Block of ...Redirect (de woordvolgorde verschilt per taal)
            var verb = rule.IsRedirect ? "Redirect" : "Block";

            // Een domeinregel hangt alleen van het domein af; adressen en user-agents hoeven dan niet getoetst
            if (rule.Target == TrafficRule.TargetHost) return FindHostProblem(rule, current, verb);

            // Adresregel die doorstuurt naar een volledig adres op deze site: ook dan geen lus
            string loopTarget;
            if (rule.IsRedirect && !string.IsNullOrEmpty(current.Host) && RuleEngine.WouldLoop(rule, current.Host, out loopTarget))
            {
                return Res.Format("Safety.LoopOwnSite", rule.Name, loopTarget);
            }

            // Geldt de regel alleen op bepaalde domeinen, dan daar toetsen (anders zou hij nergens aanslaan)
            var hosts = rule.Hosts.Length > 0 ? rule.Hosts : new[] { NeutralHost };
            foreach (var host in hosts)
            {
                var where = rule.Hosts.Length > 0 ? Res.Format("Safety.OnHost", host) : string.Empty;

                foreach (var path in With(ProtectedPaths, current.Path))
                {
                    if (rule.IsMatch(new RequestInfo(path, BrowserUserAgent, host)))
                    {
                        return Res.Format("Safety.Path" + verb, rule.Name, path, where);
                    }
                }

                foreach (var agent in With(ProtectedUserAgents, current.UserAgent))
                {
                    if (rule.IsMatch(new RequestInfo("/", agent, host)))
                    {
                        return Res.Format("Safety.Agent" + verb, rule.Name, agent, where);
                    }
                }
            }

            return FindHostProblem(rule, current, verb);
        }

        private static string FindHostProblem(CompiledRule rule, RequestInfo current, string verb)
        {
            foreach (var host in ProtectedHosts)
            {
                if (rule.IsMatch(new RequestInfo("/", BrowserUserAgent, host)))
                {
                    return Res.Format("Safety.HostTooBroad" + verb, rule.Name, host);
                }
            }

            if (!string.IsNullOrEmpty(current.Host) && rule.IsMatch(new RequestInfo("/", BrowserUserAgent, current.Host)))
            {
                return Res.Format("Safety.OwnHost" + verb, rule.Name, current.Host);
            }

            return null;
        }

        private static IEnumerable<string> With(string[] list, string extra)
        {
            return string.IsNullOrEmpty(extra) ? list : list.Concat(new[] { extra });
        }
    }
}
