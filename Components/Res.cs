using System;
using System.Globalization;

namespace Bond.BondTrafficControl.Components
{
    /// <summary>
    /// Teksten voor de gebruiker, uit App_LocalResources/View.resx (Engels, standaard) en View.nl-NL.resx enz.
    /// De taal is de UI-cultuur van de huidige thread; de API zet die op de taal van de pagina.
    /// </summary>
    internal static class Res
    {
        public const string ResourceFile = "~/DesktopModules/BondTrafficControl/App_LocalResources/View.resx";

        /// <summary>
        /// Zoekt een tekst op (sleutel, taal). Standaard via DNN; te vervangen voor tests buiten DNN.
        /// </summary>
        public static Func<string, string, string> Lookup = (key, culture) =>
            DotNetNuke.Services.Localization.Localization.GetString(key, ResourceFile, culture);

        public static string Get(string key)
        {
            string value = null;
            try
            {
                value = Lookup(key, CultureInfo.CurrentUICulture.Name);
            }
            catch
            {
                // Buiten een DNN-context (of bij een fout in de vertalingen) liever de sleutel dan een crash
            }
            return string.IsNullOrEmpty(value) ? key : value;
        }

        /// <summary>Als <see cref="Get"/>, maar met een eigen terugvaltekst als de sleutel niet te vinden is.</summary>
        public static string GetOr(string key, string fallback)
        {
            var value = Get(key);
            return value == key ? fallback : value;
        }

        public static string Format(string key, params object[] args)
        {
            var template = Get(key);
            try
            {
                return string.Format(CultureInfo.CurrentCulture, template, args);
            }
            catch (FormatException)
            {
                // Foute vertaling (bv. {3} te veel): toon dan in elk geval de sleutel met de waarden
                return key + ": " + string.Join(", ", args);
            }
        }
    }
}
