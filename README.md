# BondTrafficControl

DNN-module die ongewenst verkeer tegenhoudt of doorstuurt **voordat DNN het verzoek afhandelt**. Denk aan scans naar WordPress, `.php`-bestanden, AI-bots en oude domeinen.

De module vervangt de IIS URL Rewrite-regels die je anders in `web.config` zet. Je beheert de regels in een scherm voor superusers en hoeft na de installatie niets meer aan `web.config` te veranderen.

Het belangrijkste doel is minder 404-meldingen in het DNN-log. Een verzoek dat de module tegenhoudt, komt nooit bij DNN aan en belandt dus ook niet in het log.

## Inhoud

- [Functies](#functies)
- [Vereisten](#vereisten)
- [Installatie](#installatie)
- [Regels maken](#regels-maken)
- [Vangnet](#vangnet)
- [Logboek en statistieken](#logboek-en-statistieken)
- [Bestanden op de server](#bestanden-op-de-server)
- [Vertalingen](#vertalingen)
- [Snelheid](#snelheid)
- [Samen met andere regels en modules](#samen-met-andere-regels-en-modules)
- [Verwijderen](#verwijderen)
- [Ontwikkelen](#ontwikkelen)

## Functies

- Je toetst op **adres** (pad), **user-agent** of **domein**.
- Een verzoek tegenhouden doe je met **404**, **403** of **410**.
- Doorsturen doe je met **301** of **302**. Bij een regel op domein ga je naar een volledig adres. Bij een regel op adres mag het doel ook een pagina op de site zijn (`/pagina`). Met `{path}` neem je het opgevraagde pad mee.
- Met **Alleen voor domeinen** geldt een regel op adres of user-agent alleen op bepaalde sites. Zo kan `/actie` op elke site naar een ander adres gaan.
- **Uitzonderingen** per regel: matcht een uitzondering, dan slaat de regel niet aan.
- In het **testvak** probeer je een adres en user-agent uit tegen de regels die op het scherm staan, ook als ze nog niet zijn opgeslagen.
- Een **vangnet** weigert regels die de site of het beheer onbereikbaar zouden maken, en ook lussen bij doorsturen.
- Je krijgt **tellers** per regel en een **logboek** per dag.
- Er staan **voorbeelden** en uitleg in het scherm.
- De teksten zijn **meertalig**: Engels en Nederlands zitten erin.

## Vereisten

- DNN 9.2.0 of hoger. Ontwikkeld en getest op DNN 10.4.
- .NET Framework 4.7.2 of hoger.
- IIS in de geïntegreerde pipeline-modus, de standaard voor DNN.

## Installatie

1. Installeer `BondTrafficControl_<versie>_Install.zip` via **Extensies** in DNN, als superuser.
2. De installatie voegt de HttpModule als **eerste** toe aan `system.webServer/modules` in `web.config`:

   ```xml
   <add name="BondTrafficControl" type="Bond.BondTrafficControl.Components.TrafficControlModule, BondTrafficControl" />
   ```

   Doordat de module zonder `preCondition` is geregistreerd, ziet hij ook verzoeken naar bestanden die niet door ASP.NET gaan, zoals `.php`.
3. Zet de module op een pagina die alleen superusers kunnen zien. Het beheer werkt alleen voor superusers, want de regels gelden voor de hele installatie.
4. Zet de standaardregels aan die je wilt gebruiken, of maak eigen regels. Klik daarna op **Opslaan**.

> **Let op:** de module komt in `web.config` te staan. Kan de dll niet laden, bijvoorbeeld door een te oude .NET-versie, dan start de hele site niet. Installeer een nieuwe versie daarom eerst op een testsite.

### Standaardregels

Bij een nieuwe installatie staan er drie regels klaar. Ze staan **uit**.

| Regel | Toetst op | Actie |
|---|---|---|
| Andere CMS'en, tools en gevoelige bestanden | Adres | 404 |
| Niet-ondersteunde extensies | Adres | 404 |
| AI-bots en scrapers (met uitzondering voor Googlebot en bingbot) | User-agent | 403 |

## Regels maken

Elke regel heeft een naam, een aan/uit-schakelaar en een keuze waarop hij toetst. Daarnaast heeft hij een actie, patronen en uitzonderingen, en optioneel een doeladres en "Alleen voor domeinen".

De regels worden **van boven naar beneden** getoetst. De eerste regel die aanslaat, bepaalt wat er gebeurt. Met de pijltjes verander je de volgorde.

### Patronen

Je zet één patroon per regel, en hoofdletters maken niet uit.

| Soort | Voorbeeld | Betekenis |
|---|---|---|
| Gewone tekst | `/wp-` | Slaat aan als de tekst ergens in het pad voorkomt |
| Wildcard | `*.php`, `/wordpress/*` | `*` en `?` moeten het **hele** pad dekken |
| Reguliere expressie | `regex:^/(wordpress\|wp)(/\|$)` | .NET-regex, hoofdletterongevoelig, met een tijdslimiet van 50 ms |
| Commentaar | `# CMS'en` | Wordt overgeslagen |

- Bij **Adres** wordt alleen het pad getoetst, zonder domein en zonder querystring.
- Bij **Domein** is gewone tekst een exacte domeinnaam of een subdomein daarvan. `voorbeeld.nl` geldt ook voor `www.voorbeeld.nl`, maar niet voor `oudvoorbeeld.nl`. Vul geen `http://` of pad in: zo'n regel wordt geweigerd.

### Voorbeelden

| Doel | Toetst op | Actie | Patronen | Overig |
|---|---|---|---|---|
| WordPress-scans | Adres | 404 | `regex:^/(wordpress\|wp\|wp-admin\|wp-content\|wp-includes)(/\|$)` | |
| PHP en ASP | Adres | 404 | `*.php`, `*.asp` | |
| XML behalve de sitemap | Adres | 404 | `*.xml` | Uitzondering: `/sitemap.xml` |
| AI-bots | User-agent | 403 | `GPTBot`, `ClaudeBot`, `CCBot` | Uitzonderingen: `Googlebot`, `bingbot` |
| Pagina definitief weg | Adres | 410 | `regex:^/producten/oude-serie(/\|$)` | |
| Oud domein | Domein | 301 | `oudebedrijfsnaam.nl` | Doel: `https://www.nieuwebedrijfsnaam.nl/{path}` |
| Campagneadres op één site | Adres | 302 | `regex:^/actie$` | Doel: `/nl/acties/kerst-2026`, alleen voor `domeina.nl` |

Meer voorbeelden staan in het beheerscherm onder **Voorbeelden**.

### Wat hoort hier niet

- **HTTP naar HTTPS** doorsturen: laat dat in IIS of in de SSL-instelling van DNN.
- Uitgebreid SEO-redirectbeheer met honderden oude pagina's: daarvoor zijn modules zoals 40Fingers SEO Redirect geschikter. Zie [Samen met andere regels en modules](#samen-met-andere-regels-en-modules).

## Vangnet

Bij **Opslaan** controleert de module of een regel iets raakt wat bereikbaar moet blijven. Is dat zo, dan wordt er niets opgeslagen. Boven de knoppen verschijnt een rode melding die per regel zegt wat er mis is.

Het vangnet weigert onder meer:

- Adressen zoals de homepage, `Default.aspx`, het inlogscherm, `/Admin`, `robots.txt`, `sitemap.xml`, skins, afbeeldingen in `Portals`, `DependencyHandler.axd` en de API van DNN. Het pad waarop je zelf werkt, valt hier ook onder.
- Gewone browsers en zoekmachines: Chrome, Edge, Firefox, Safari, mobiel, Googlebot en bingbot.
- Domeinregels die (vrijwel) elk domein raken, of het domein waarop je nu werkt.
- Een doorstuurdoel dat zelf weer onder de regel valt, omdat dat een oneindige lus geeft.
- Een ongeldig patroon, domein of doeladres, of een ingeschakelde regel zonder patronen.

Bij het laden van het regelbestand wordt hetzelfde gecontroleerd. Een onveilige regel die toch in het bestand staat, bijvoorbeeld na handmatig aanpassen, wordt overgeslagen en in het DNN-log gemeld. De andere regels blijven gewoon werken.

Het beheerscherm (`/API/BondTrafficControl/`) is altijd bereikbaar, wat de regels ook zeggen. Gaat er bij het toetsen iets mis, dan wordt het verzoek doorgelaten: de module mag de site nooit platleggen.

## Logboek en statistieken

### Tellers

- Per regel zie je hoe vaak hij is aangeslagen en wanneer voor het laatst.
- De tellers worden elke minuut weggeschreven.
- Met **Tellers op nul** begin je opnieuw.

### Logboek

Onder **Logboek** in het beheerscherm zet je het logboek aan of uit. Elk tegengehouden of doorgestuurd verzoek komt dan in een eigen bestand per dag:

```
Portals/_default/Logs/BondTrafficControl/traffic20261208.resources
```

```
2026-12-08 13:20:01.123 +01:00 [INF] 404 | Niet-ondersteunde extensies | 85.144.12.0 | www.site.nl | GET /test.php | Mozilla/5.0 ...
2026-12-08 13:20:05.456 +01:00 [INF] 301 | Oud domein | 85.144.12.0 | oudebedrijfsnaam.nl | GET /contact | Mozilla/5.0 ... | -> https://www.nieuwebedrijfsnaam.nl/contact
```

- Elke regel bevat de tijd, de statuscode, de regel, het IP-adres, het domein, de methode en het adres, de user-agent en eventueel het doel.
- IP-adressen worden standaard ingekort: IPv4 tot `/24` (`85.144.12.0`), IPv6 tot `/48`. Een volledig IP-adres is een persoonsgegeven onder de AVG. Je kunt volledige adressen aanzetten met **Volledige IP-adressen opslaan**.
- De laatste **30 dagen** worden bewaard, maximaal **50 MB** per dag.
- Regels worden elke 5 seconden in één keer weggeschreven, zodat een verzoek nooit op de schijf wacht.
- Openen kan met elke teksteditor. Het bestand blijft leesbaar terwijl er naar wordt geschreven.

Fouten van de module zelf gaan naar het gewone DNN-log, in het Engels.

## Bestanden op de server

| Bestand | Inhoud |
|---|---|
| `Portals/_default/BondTrafficControl/rules.json.resources` | Regels en instellingen |
| `Portals/_default/BondTrafficControl/stats.json.resources` | Tellers |
| `Portals/_default/Logs/BondTrafficControl/traffic<datum>.resources` | Logboek |

- De extensie `.resources` wordt door de request filtering van IIS geblokkeerd. Deze bestanden zijn dus nooit via de browser op te vragen.
- Wegschrijven gebeurt atomair: eerst naar een tijdelijk bestand en dan vervangen. Een half geschreven bestand kan dus niet voorkomen.
- De module controleert elke 30 seconden of `rules.json.resources` is gewijzigd. Bij een webfarm of handmatige wijziging zijn nieuwe regels zo binnen een halve minuut actief.
- Een oud bestand in `App_Data` (van versies vóór 01.02.00) wordt bij de eerste start automatisch overgezet.
- Regels met de oude actie "Abort" worden automatisch 404. Abort is vervallen omdat browsers een afgebroken verbinding opnieuw proberen, waardoor één bezoek meerdere keren werd geteld.

## Vertalingen

Alle teksten staan in `DesktopModules/BondTrafficControl/App_LocalResources/`:

| Bestand | Taal |
|---|---|
| `View.resx` | Engels (standaard) |
| `View.nl-NL.resx` | Nederlands |

- **Taal toevoegen:** zet er een bestand naast, bijvoorbeeld `View.de-DE.resx`, of gebruik de taaleditor van DNN.
- **Taal kiezen:** het beheerscherm volgt de taal van de pagina.
- **Teksten in de pagina:** `view.html` gebruikt de `[Resx:{key:"..."}]`-tokens van DNN. De teksten die het script nodig heeft, staan als verborgen spans met een `data-key` in de pagina. De help en de voorbeelden staan als HTML in de sleutels `Help.Html` en `Examples.Html`.
- **Teksten van de server:** foutmeldingen van de API en het vangnet komen uit hetzelfde resx-bestand. Het script stuurt de paginataal mee in de header `X-BTC-Culture`.
- **Aanhalingstekens:** teksten die in een HTML-attribuut komen, zoals placeholders, mogen geen `"` bevatten.

## Snelheid

- De regels staan gecompileerd in het geheugen. Het toetsen van één patroon kost ongeveer 0,17 µs. Bij 100 regels met elk 10 patronen is dat ongeveer 0,12 ms per verzoek, en alleen als geen enkele regel aanslaat.
- Een regel op een domein dat niet bij het verzoek hoort, wordt direct overgeslagen.
- Staan er geen actieve regels, dan doet de module niets.

## Samen met andere regels en modules

- **Bestaande URL Rewrite-regels in `web.config`** blijven gewoon werken. IIS voert ze vóór deze module uit, dus wat daar al wordt tegengehouden, komt hier niet meer langs. Zet de regels over naar BondTrafficControl en haal ze daarna weg uit `web.config`.
- **40Fingers SEO Redirect** vult deze module aan. Die module richt zich op redirects van oude pagina's en heeft geen blokkades of user-agentfilters. Laat BondTrafficControl **vóór** die module staan in `system.webServer/modules`. Dat gebeurt vanzelf bij de installatie.

## Verwijderen

Verwijder de module via **Extensies**. De verwijdering haalt de HttpModule uit `web.config`. De bestanden in `Portals/_default/BondTrafficControl` en `Portals/_default/Logs/BondTrafficControl` blijven staan. Verwijder ze met de hand als je ze niet meer nodig hebt.

## Ontwikkelen

### Projectindeling

| Map of bestand | Inhoud |
|---|---|
| `Components/TrafficControlModule.cs` | HttpModule: toetst elk verzoek bij `BeginRequest` |
| `Components/RuleEngine.cs` | Patronen compileren en toetsen, redirects en lussen |
| `Components/SafetyCheck.cs` | Vangnet |
| `Components/RuleStore.cs` | Opslag, cache, tellers en testen |
| `Components/RequestLog.cs` | Logboek per dag |
| `Components/DefaultRules.cs` | Standaardregels |
| `Components/Res.cs` | Teksten uit de resx voor de server |
| `Services/RulesController.cs` | API voor het beheerscherm (alleen superusers) |
| `view.html`, `js/view.js`, `css/view.css` | Beheerscherm (DNN HTML-module) |
| `App_LocalResources/` | Teksten |
| `BondTrafficControl.dnn` | Manifest, inclusief de `web.config`-aanpassing |

### API

Alle aanroepen vereisen een superuser. De POST-aanroepen vereisen bovendien het anti-forgery-token.

| Methode | Adres | Doel |
|---|---|---|
| GET | `/API/BondTrafficControl/Rules/Get` | Regels, instellingen en tellers |
| POST | `/API/BondTrafficControl/Rules/Save` | Opslaan. Geeft 400 met `Errors` als het vangnet of de controle een regel weigert. |
| POST | `/API/BondTrafficControl/Rules/Test` | Test een adres en user-agent tegen de meegestuurde regels |
| POST | `/API/BondTrafficControl/Rules/ResetStats` | Tellers op nul |

### Bouwen

```
MSBuild.exe BondTrafficControl.csproj /p:Configuration=Release
```

Dit maakt `..\packages\BondTrafficControl_<versie>_Install.zip`. Bij een nieuwe versie verhoog je het versienummer in `BondTrafficControl.dnn` en `Properties/AssemblyInfo.cs`, en vul je `ReleaseNotes.txt` aan.

De DNN-referenties staan in `_external`.
