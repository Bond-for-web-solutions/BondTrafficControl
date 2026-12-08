using System.Collections.Generic;

namespace Bond.BondTrafficControl.Components
{
    /// <summary>
    /// Eén regel zoals hij in rules.json.resources staat en in het beheerscherm wordt bewerkt.
    /// </summary>
    public class TrafficRule
    {
        public const string TargetUrl = "Url";
        public const string TargetUserAgent = "UserAgent";
        public const string TargetHost = "Host";

        public const string Action403 = "403";
        public const string Action404 = "404";
        public const string Action410 = "410";
        public const string Action301 = "301";
        public const string Action302 = "302";

        /// <summary>Vervallen actie (verbinding verbreken); wordt bij het laden omgezet naar 404.</summary>
        public const string ActionAbortObsolete = "Abort";

        public string Id { get; set; }
        public string Name { get; set; }
        public bool Enabled { get; set; }

        /// <summary>Waar de patronen op worden getoetst: "Url" (pad zonder querystring), "UserAgent" of "Host" (domeinnaam).</summary>
        public string Target { get; set; }

        /// <summary>"403", "404" of "410" (tegenhouden), of "301"/"302" (doorsturen; bij Target "Host" of "Url").</summary>
        public string Action { get; set; }

        /// <summary>
        /// Doeladres bij doorsturen, bv. https://www.rotary.nl/vlaardingen/ ; bij een adresregel mag ook /pagina (op dezelfde site).
        /// {path} wordt vervangen door pad en querystring van het oorspronkelijke verzoek.
        /// </summary>
        public string RedirectUrl { get; set; }

        /// <summary>Eén patroon per regel; de regel slaat aan als één patroon matcht.</summary>
        public List<string> Patterns { get; set; }

        /// <summary>Uitzonderingen op hetzelfde doel; matcht er één, dan slaat de regel niet aan.</summary>
        public List<string> Exceptions { get; set; }

        /// <summary>
        /// Optioneel, bij regels op adres of user-agent: de regel geldt alleen op deze domeinen
        /// (en hun subdomeinen, dus domeina.nl geldt ook voor www.domeina.nl). Leeg = alle sites.
        /// </summary>
        public List<string> Hosts { get; set; }

        public TrafficRule()
        {
            Enabled = true;
            Target = TargetUrl;
            Action = Action404;
            Patterns = new List<string>();
            Exceptions = new List<string>();
            Hosts = new List<string>();
        }

        public static bool IsRedirect(string action)
        {
            return action == Action301 || action == Action302;
        }
    }

    /// <summary>Inhoud van rules.json.resources.</summary>
    public class TrafficRuleSet
    {
        public int Version { get; set; }
        public TrafficSettings Settings { get; set; }
        public List<TrafficRule> Rules { get; set; }

        public TrafficRuleSet()
        {
            Version = 1;
            Settings = new TrafficSettings();
            Rules = new List<TrafficRule>();
        }
    }

    /// <summary>Algemene instellingen, opgeslagen naast de regels.</summary>
    public class TrafficSettings
    {
        /// <summary>Elk tegengehouden of doorgestuurd verzoek loggen in ~/Portals/_default/Logs/BondTrafficControl.</summary>
        public bool LogEnabled { get; set; }

        /// <summary>Volledige IP-adressen loggen. Standaard uit: dan wordt het laatste deel weggelaten (AVG).</summary>
        public bool LogFullIp { get; set; }


        public TrafficSettings()
        {
            LogEnabled = true;
            LogFullIp = false;
        }

        public TrafficSettings Normalized()
        {
            return new TrafficSettings
            {
                LogEnabled = LogEnabled,
                LogFullIp = LogFullIp
            };
        }
    }

    /// <summary>Statistiek van één regel, zoals hij in stats.json.resources en naar het beheerscherm gaat.</summary>
    public class RuleStatInfo
    {
        public long Hits { get; set; }
        public string LastHitUtc { get; set; }
    }
}
