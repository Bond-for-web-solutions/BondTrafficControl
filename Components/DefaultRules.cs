using System.Collections.Generic;

namespace Bond.BondTrafficControl.Components
{
    /// <summary>
    /// Startregels bij de eerste installatie, overgenomen uit de rewrite-regels die we in web.config gebruikten.
    /// Ze staan uit, zodat installeren niets verandert; zet ze in het beheerscherm aan.
    /// </summary>
    internal static class DefaultRules
    {
        public static List<TrafficRule> Create()
        {
            return new List<TrafficRule>
            {
                new TrafficRule
                {
                    Id = "default-cms",
                    Name = Res.GetOr("Default.CmsName", "Other CMSs, tools and sensitive files"),
                    Enabled = false,
                    Target = TrafficRule.TargetUrl,
                    Action = TrafficRule.Action404,
                    Patterns = new List<string>
                    {
                        Res.GetOr("Default.CmsComment1", "# CMS & tools"),
                        "regex:^/(wordpress|wp)(/|$)",
                        "joomla",
                        "/wp-",
                        "/rssid",
                        "filezilla",
                        "phpmyadmin",
                        "phpinfo",
                        Res.GetOr("Default.CmsComment2", "# Version control & packages"),
                        "/.git",
                        "/.svn",
                        "/.hg",
                        "/node_modules",
                        Res.GetOr("Default.CmsComment3", "# Cloud and deployment configuration"),
                        "/.aws",
                        "/.azure",
                        "/.kube",
                        "/.docker",
                        Res.GetOr("Default.CmsComment4", "# Credentials & system files"),
                        "/.env",
                        "/.config",
                        "/.DS_Store"
                    }
                },
                new TrafficRule
                {
                    Id = "default-extensions",
                    Name = Res.GetOr("Default.ExtName", "Unsupported extensions"),
                    Enabled = false,
                    Target = TrafficRule.TargetUrl,
                    Action = TrafficRule.Action404,
                    Patterns = new List<string> { "*.php", "*.ini", "*.ftpconfig" }
                },
                new TrafficRule
                {
                    Id = "default-aibots",
                    Name = Res.GetOr("Default.AiName", "AI bots and scrapers"),
                    Enabled = false,
                    Target = TrafficRule.TargetUserAgent,
                    Action = TrafficRule.Action403,
                    Patterns = new List<string>
                    {
                        "GPTBot", "OAI-SearchBot", "ChatGPT-User",
                        "ClaudeBot", "Claude-SearchBot", "Claude-User", "anthropic-ai",
                        "PerplexityBot", "Perplexity-User",
                        "Bytespider", "CCBot",
                        "FacebookBot", "Meta-ExternalAgent", "Meta-ExternalFetcher",
                        "Google-Extended", "Amazonbot", "Applebot-Extended",
                        "Cohere-ai", "YouBot", "DuckAssistBot", "Diffbot",
                        "ImagesiftBot", "Omgilibot", "webzio-extended", "MistralAI-User"
                    },
                    Exceptions = new List<string>
                    {
                        Res.GetOr("Default.AiComment", "# Never block regular search engines"),
                        "Googlebot", "Google-InspectionTool", "bingbot"
                    }
                }
            };
        }
    }
}
