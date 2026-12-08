using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Web.Http;
using System.Web.Http.Controllers;
using Bond.BondTrafficControl.Components;
using DotNetNuke.Services.Exceptions;
using DotNetNuke.Web.Api;

namespace Bond.BondTrafficControl.Services
{
    /// <summary>
    /// Beheer van de regels; alleen voor superusers (de regels gelden voor de hele installatie).
    ///   GET  /API/BondTrafficControl/Rules/Get
    ///   POST /API/BondTrafficControl/Rules/Save
    ///   POST /API/BondTrafficControl/Rules/Test
    ///   POST /API/BondTrafficControl/Rules/ResetStats
    /// </summary>
    [RequireHost]
    public class RulesController : DnnApiController
    {
        /// <summary>Meldingen in de taal van de pagina (het script stuurt die mee).</summary>
        protected override void Initialize(HttpControllerContext controllerContext)
        {
            base.Initialize(controllerContext);
            PageCulture.Apply(controllerContext.Request);
        }

        [HttpGet]
        public HttpResponseMessage Get()
        {
            try
            {
                return Request.CreateResponse(HttpStatusCode.OK, new RulesResponse
                {
                    Rules = RuleStore.GetRules(),
                    Settings = RuleStore.GetSettings(),
                    Stats = RuleStore.GetStats()
                });
            }
            catch (Exception ex)
            {
                Exceptions.LogException(ex);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, Res.Get("Api.LoadFailed"));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public HttpResponseMessage Save(SaveRequest request)
        {
            try
            {
                var referrer = Request.Headers.Referrer;
                var current = new RequestInfo(
                    referrer == null ? null : referrer.AbsolutePath,
                    Request.Headers.UserAgent == null ? null : Request.Headers.UserAgent.ToString(),
                    Request.RequestUri.Host);

                var errors = RuleStore.Save(request == null ? null : request.Rules, request == null ? null : request.Settings, current);

                if (errors.Count > 0)
                {
                    return Request.CreateResponse(HttpStatusCode.BadRequest, new ErrorResponse
                    {
                        Message = Res.Get("Api.NotSaved"),
                        Errors = errors
                    });
                }

                return Get();
            }
            catch (Exception ex)
            {
                Exceptions.LogException(ex);
                return Request.CreateErrorResponse(HttpStatusCode.InternalServerError, Res.Get("Api.SaveFailed"));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public HttpResponseMessage Test(TestRequest request)
        {
            if (request == null) return Request.CreateErrorResponse(HttpStatusCode.BadRequest, Res.Get("Api.NoTestData"));
            return Request.CreateResponse(HttpStatusCode.OK,
                RuleStore.Test(request.Rules, request.Url, request.UserAgent, Request.RequestUri.Host));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public HttpResponseMessage ResetStats()
        {
            RuleStore.ResetStats();
            return Get();
        }
    }

    public class RulesResponse
    {
        public List<TrafficRule> Rules { get; set; }
        public TrafficSettings Settings { get; set; }
        public Dictionary<string, RuleStatInfo> Stats { get; set; }
    }

    public class ErrorResponse
    {
        public string Message { get; set; }
        public List<string> Errors { get; set; }
    }

    public class SaveRequest
    {
        public List<TrafficRule> Rules { get; set; }
        public TrafficSettings Settings { get; set; }
    }

    public class TestRequest
    {
        public List<TrafficRule> Rules { get; set; }
        public string Url { get; set; }
        public string UserAgent { get; set; }
    }
}
