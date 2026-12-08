using DotNetNuke.Web.Api;

namespace Bond.BondTrafficControl.Services
{
    public class RouteMapper : IServiceRouteMapper
    {
        public void RegisterRoutes(IMapRoute mapRouteManager)
        {
            // /API/BondTrafficControl/{controller}/{action}
            mapRouteManager.MapHttpRoute("BondTrafficControl", "default", "{controller}/{action}",
                new[] { "Bond.BondTrafficControl.Services" });
        }
    }
}
