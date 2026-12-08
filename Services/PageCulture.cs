using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;

namespace Bond.BondTrafficControl.Services
{
    /// <summary>
    /// De taal van de pagina, die view.js in de header X-BTC-Culture meestuurt (uit &lt;html lang&gt;),
    /// zodat meldingen van de API in dezelfde taal zijn als het scherm.
    /// </summary>
    internal static class PageCulture
    {
        public const string HeaderName = "X-BTC-Culture";

        public static CultureInfo Apply(HttpRequestMessage request)
        {
            CultureInfo culture = null;
            IEnumerable<string> values;
            if (request.Headers.TryGetValues(HeaderName, out values))
            {
                try
                {
                    var name = values.FirstOrDefault();
                    if (!string.IsNullOrWhiteSpace(name)) culture = CultureInfo.GetCultureInfo(name.Trim());
                }
                catch (CultureNotFoundException)
                {
                    // onbekende taal: houd de taal die DNN al heeft gekozen
                }
            }

            culture = culture ?? Thread.CurrentThread.CurrentUICulture;
            Thread.CurrentThread.CurrentUICulture = culture;
            return culture;
        }
    }
}
