using System;
using System.Threading;
using System.Web;
using DotNetNuke.Instrumentation;

namespace Bond.BondTrafficControl.Components
{
    /// <summary>
    /// Toetst elk binnenkomend verzoek aan de regels en houdt het zo nodig tegen of stuurt het door,
    /// nog vóór DNN er iets mee doet.
    /// Wordt bij installatie van de module als eerste in system.webServer/modules gezet (zie BondTrafficControl.dnn).
    /// Gaat er hier iets mis, dan wordt het verzoek gewoon doorgelaten: deze module mag de site nooit platleggen.
    /// </summary>
    public class TrafficControlModule : IHttpModule
    {
        private static readonly ILog Logger = LoggerSource.Instance.GetLogger(typeof(TrafficControlModule));

        /// <summary>Het beheerscherm blijft altijd bereikbaar, wat de regels ook zeggen.</summary>
        private const string ManagementApiPath = "/API/BondTrafficControl/";

        private static int _lastErrorLog;

        public void Init(HttpApplication application)
        {
            application.BeginRequest += OnBeginRequest;
        }

        public void Dispose()
        {
        }

        private static void OnBeginRequest(object sender, EventArgs e)
        {
            var application = (HttpApplication)sender;
            try
            {
                var rules = RuleStore.GetActiveRules();
                if (rules.Length == 0) return;

                var request = application.Context.Request;
                var path = request.Path ?? string.Empty;
                if (path.IndexOf(ManagementApiPath, StringComparison.OrdinalIgnoreCase) >= 0) return;

                var hit = RuleEngine.FindMatch(rules, new RequestInfo(path, request.UserAgent, request.Url.Host));
                if (hit == null) return;

                var redirectLocation = hit.IsRedirect ? hit.GetRedirectLocation(request.Url.PathAndQuery) : null;

                // Eerst tegenhouden/doorsturen; tellen en loggen daarna, zodat een fout daarin dit nooit kan verhinderen
                Apply(application, hit, redirectLocation);
                RecordAndLog(request, hit, redirectLocation);
            }
            catch (Exception ex)
            {
                LogError("BondTrafficControl: error while checking a request; the request was let through.", ex);
            }
        }

        private static void RecordAndLog(HttpRequest request, CompiledRule hit, string redirectLocation)
        {
            try
            {
                RuleStore.RecordHit(hit.Id);

                var settings = RuleStore.GetSettings();
                if (settings.LogEnabled)
                {
                    RequestLog.Write(hit, request.UserHostAddress, request.Url.Host, request.HttpMethod,
                        request.Url.PathAndQuery, request.UserAgent, redirectLocation, settings.LogFullIp);
                }
            }
            catch (Exception ex)
            {
                LogError("BondTrafficControl: the request was handled, but counting or logging failed.", ex);
            }
        }

        /// <summary>Hooguit eens per minuut loggen, zodat een terugkerende fout het logboek niet laat vollopen.</summary>
        private static void LogError(string message, Exception ex)
        {
            var now = Environment.TickCount;
            var last = _lastErrorLog;
            if (unchecked(now - last) > 60000 && Interlocked.CompareExchange(ref _lastErrorLog, now, last) == last)
            {
                Logger.Error(message, ex);
            }
        }

        /// <summary>
        /// Beantwoordt het verzoek zelf en slaat de rest van de pipeline over, zodat DNN het niet ziet
        /// (en dus ook geen 404 in zijn log zet).
        /// </summary>
        private static void Apply(HttpApplication application, CompiledRule rule, string redirectLocation)
        {
            var context = application.Context;
            var response = context.Response;
            response.Clear();
            response.StatusCode = rule.StatusCode;
            response.TrySkipIisCustomErrors = true;

            if (rule.IsRedirect)
            {
                response.RedirectLocation = redirectLocation;
                if (rule.StatusCode == 302) response.Cache.SetCacheability(HttpCacheability.NoCache);
            }
            else
            {
                response.ContentType = "text/plain";
                response.Cache.SetCacheability(HttpCacheability.NoCache);
                response.Write(StatusText(rule.StatusCode));
            }

            application.CompleteRequest();
        }

        private static string StatusText(int statusCode)
        {
            switch (statusCode)
            {
                case 403: return "403 Forbidden: access is denied.";
                case 404: return "404 Not Found";
                case 410: return "410 Gone";
                default: return statusCode.ToString();
            }
        }
    }
}
