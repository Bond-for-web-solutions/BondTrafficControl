# BondTrafficControl

A DNN module that blocks or redirects unwanted traffic before DNN handles the request. Think of scans for WordPress, `.php` files, AI bots and old domains.

The module replaces the IIS URL Rewrite rules you would otherwise put in `web.config`. You manage the rules in a screen for superusers, and after installation you no longer need to change `web.config`.

The main goal is fewer 404 messages in the DNN log. A request the module blocks never reaches DNN, so it never ends up in the log.

## Contents

- [Features](#features)
- [Requirements](#requirements)
- [Installation](#installation)
- [Creating rules](#creating-rules)
- [Safety net](#safety-net)
- [Log and statistics](#log-and-statistics)
- [Files on the server](#files-on-the-server)
- [Translations](#translations)
- [Performance](#performance)
- [Together with other rules and modules](#together-with-other-rules-and-modules)
- [Removal](#removal)
- [Development](#development)

## Features

- You match on **address** (path), **user-agent** or **domain**.
- You block a request with **404**, **403** or **410**.
- You redirect with **301** or **302**. With a domain rule, you redirect to a full address. With a path rule, the target may also be a page on the site (`/page`). Use `{path}` to carry over the requested path.
- With **Only for domains**, a path or user-agent rule applies only to certain sites. This way `/campaign` can go to a different address on each site.
- Exceptions per rule: if an exception matches, the rule does not fire.
- In the test box you try an address and user-agent against the rules on screen, even if they have not been saved yet.
- A safety net rejects rules that would make the site or the admin unreachable, and also redirect loops.
- You get counters per rule and a log per day.
- The screen contains examples and explanations.
- The texts are multilingual: English and Dutch are included.

## Requirements

- DNN 9.2.0 or higher. Developed and tested on DNN 10.4.
- .NET Framework 4.7.2 or higher.
- IIS in integrated pipeline mode, the default for DNN.

## Installation

Install `BondTrafficControl_<version>_Install.zip` via **Extensions** in DNN, as a superuser.

The installation adds the HttpModule as the first entry in `system.webServer/modules` in `web.config`:

```xml
<add name="BondTrafficControl" type="Bond.BondTrafficControl.Components.TrafficControlModule, BondTrafficControl" />
```

Because the module is registered without a `preCondition`, it also sees requests for files that do not go through ASP.NET, such as `.php`.

Place the module on a page that only superusers can see. The admin screen works only for superusers, because the rules apply to the entire installation.

Enable the default rules you want to use, or create your own rules. Then click **Save**.

> **Note:** the module is added to `web.config`. If the DLL cannot be loaded, for example because of a too-old .NET version, the entire site will not start. Therefore, install a new version on a test site first.

### Default rules

A new installation comes with three rules. They are switched off.

| Rule | Matches on | Action |
|---|---|---|
| Other CMSs, tools and sensitive files | Path | 404 |
| Unsupported extensions | Path | 404 |
| AI bots and scrapers (with an exception for Googlebot and bingbot) | User-agent | 403 |

## Creating rules

Every rule has a name, an on/off switch and a choice of what it matches on. It also has an action, patterns and exceptions, and optionally a target address and "Only for domains".

Rules are evaluated from top to bottom. The first rule that matches determines what happens. Use the arrows to change the order.

### Patterns

You enter one pattern per line, and case does not matter.

| Type | Example | Meaning |
|---|---|---|
| Plain text | `/wp-` | Matches if the text appears anywhere in the path |
| Wildcard | `*.php`, `/wordpress/*` | `*` and `?` must cover the entire path |
| Regular expression | `regex:^/(wordpress\|wp)(/\|$)` | .NET regex, case-insensitive, with a time limit of 50 ms |
| Comment | `# CMSs` | Skipped |

- For **Path**, only the path is matched, without the domain and without the query string.
- For **Domain**, plain text is an exact domain name or a subdomain of it. `example.com` also applies to `www.example.com`, but not to `oldexample.com`. Do not enter `http://` or a path: such a rule is rejected.

### Examples

| Goal | Matches on | Action | Patterns | Other |
|---|---|---|---|---|
| WordPress scans | Path | 404 | `regex:^/(wordpress\|wp\|wp-admin\|wp-content\|wp-includes)(/\|$)` | |
| PHP and ASP | Path | 404 | `*.php`, `*.asp` | |
| XML except the sitemap | Path | 404 | `*.xml` | Exception: `/sitemap.xml` |
| AI bots | User-agent | 403 | `GPTBot`, `ClaudeBot`, `CCBot` | Exceptions: `Googlebot`, `bingbot` |
| Page permanently gone | Path | 410 | `regex:^/products/old-series(/\|$)` | |
| Old domain | Domain | 301 | `oldcompanyname.com` | Target: `https://www.newcompanyname.com/{path}` |
| Campaign address on one site | Path | 302 | `regex:^/campaign$` | Target: `/en/campaigns/christmas-2026`, only for `domaina.com` |

More examples are in the admin screen under **Examples**.

### What does not belong here

- Redirecting HTTP to HTTPS: leave that to IIS or the SSL setting in DNN.
- Extensive SEO redirect management with hundreds of old pages: modules such as 40Fingers SEO Redirect are better suited for that. See [Together with other rules and modules](#together-with-other-rules-and-modules).

## Safety net

On **Save**, the module checks whether a rule affects something that must remain reachable. If so, nothing is saved. A red message appears above the buttons saying, per rule, what is wrong.

The safety net rejects, among other things:

- Addresses such as the homepage, `Default.aspx`, the login screen, `/Admin`, `robots.txt`, `sitemap.xml`, skins, images in Portals, `DependencyHandler.axd` and the DNN API. The path you are currently working on also falls under this.
- Regular browsers and search engines: Chrome, Edge, Firefox, Safari, mobile, Googlebot and bingbot.
- Domain rules that affect (almost) every domain, or the domain you are currently working on.
- A redirect target that itself falls under the rule, because that creates an infinite loop.
- An invalid pattern, domain or target address, or an enabled rule without patterns.

When the rules file is loaded, the same checks are applied. An unsafe rule that is in the file anyway, for example after a manual edit, is skipped and reported in the DNN log. The other rules keep working.

The admin screen (`/API/BondTrafficControl/`) is always reachable, whatever the rules say. If something goes wrong during matching, the request is let through: the module must never take the site down.

## Log and statistics

### Counters

- For each rule you see how often it has fired and when it last did.
- The counters are written out every minute.
- With **Reset counters** you start over.

### Log

Under **Log** in the admin screen you switch the log on or off. Every blocked or redirected request is then written to its own file per day:

`Portals/_default/Logs/BondTrafficControl/traffic20261208.resources`

```
2026-12-08 13:20:01.123 +01:00 [INF] 404 | Unsupported extensions | 85.144.12.0 | www.site.com | GET /test.php | Mozilla/5.0 ...
2026-12-08 13:20:05.456 +01:00 [INF] 301 | Old domain | 85.144.12.0 | oldcompanyname.com | GET /contact | Mozilla/5.0 ... | -> https://www.newcompanyname.com/contact
```

- Each line contains the time, status code, rule, IP address, domain, method and address, user-agent and, where applicable, the target.
- IP addresses are shortened by default: IPv4 to /24 (`85.144.12.0`), IPv6 to /48. A full IP address is personal data under the GDPR. You can enable full addresses with **Store full IP addresses**.
- The last 30 days are kept, with a maximum of 50 MB per day.
- Lines are written out in one batch every 5 seconds, so a request never waits for the disk.
- You can open the file with any text editor. The file stays readable while it is being written to.

Errors from the module itself go to the regular DNN log, in English.

## Files on the server

| File | Contents |
|---|---|
| `Portals/_default/BondTrafficControl/rules.json.resources` | Rules and settings |
| `Portals/_default/BondTrafficControl/stats.json.resources` | Counters |
| `Portals/_default/Logs/BondTrafficControl/traffic<date>.resources` | Log |

- The `.resources` extension is blocked by IIS request filtering. These files can therefore never be requested via the browser.
- Writing is atomic: first to a temporary file, then replacing. A half-written file therefore cannot occur.
- The module checks every 30 seconds whether `rules.json.resources` has changed. On a web farm or after a manual change, new rules are active within half a minute.
- An old file in `App_Data` (from versions before 01.02.00) is migrated automatically on first start.
- Rules with the old action "Abort" automatically become 404. Abort was dropped because browsers retry an aborted connection, which caused a single visit to be counted multiple times.

## Translations

All texts are in `DesktopModules/BondTrafficControl/App_LocalResources/`:

| File | Language |
|---|---|
| `View.resx` | English (default) |
| `View.nl-NL.resx` | Dutch |

- **Adding a language:** put a file next to them, for example `View.de-DE.resx`, or use the DNN language editor.
- **Choosing a language:** the admin screen follows the language of the page.
- **Texts in the page:** `view.html` uses DNN's `[Resx:{key:"..."}]` tokens. The texts the script needs are in the page as hidden spans with a `data-key`. The help and the examples are HTML in the keys `Help.Html` and `Examples.Html`.
- **Texts from the server:** error messages from the API and the safety net come from the same resx file. The script sends the page language in the `X-BTC-Culture` header.
- **Quotation marks:** texts that end up in an HTML attribute, such as placeholders, must not contain `"`.

## Performance

- The rules are compiled in memory. Matching a single pattern costs about 0.17 µs. With 100 rules of 10 patterns each, that is about 0.12 ms per request, and only when no rule matches.
- A rule for a domain that does not belong to the request is skipped immediately.
- If there are no active rules, the module does nothing.

## Together with other rules and modules

- Existing URL Rewrite rules in `web.config` keep working. IIS runs them before this module, so whatever is already blocked there does not get past to this module. Move the rules to BondTrafficControl and then remove them from `web.config`.
- **40Fingers SEO Redirect** complements this module. That module focuses on redirects of old pages and has no blocking or user-agent filters. Keep BondTrafficControl before that module in `system.webServer/modules`. This happens automatically during installation.

## Removal

Remove the module via **Extensions**. The removal takes the HttpModule out of `web.config`. The files in `Portals/_default/BondTrafficControl` and `Portals/_default/Logs/BondTrafficControl` remain. Delete them by hand if you no longer need them.

## Development

### Project layout

| Folder or file | Contents |
|---|---|
| `Components/TrafficControlModule.cs` | HttpModule: evaluates every request at `BeginRequest` |
| `Components/RuleEngine.cs` | Compiling and matching patterns, redirects and loops |
| `Components/SafetyCheck.cs` | Safety net |
| `Components/RuleStore.cs` | Storage, cache, counters and testing |
| `Components/RequestLog.cs` | Daily log |
| `Components/DefaultRules.cs` | Default rules |
| `Components/Res.cs` | Texts from the resx for the server |
| `Services/RulesController.cs` | API for the admin screen (superusers only) |
| `view.html`, `js/view.js`, `css/view.css` | Admin screen (DNN HTML module) |
| `App_LocalResources/` | Texts |
| `BondTrafficControl.dnn` | Manifest, including the `web.config` change |

### API

All calls require a superuser. The POST calls additionally require the anti-forgery token.

| Method | Address | Purpose |
|---|---|---|
| GET | `/API/BondTrafficControl/Rules/Get` | Rules, settings and counters |
| POST | `/API/BondTrafficControl/Rules/Save` | Save. Returns 400 with `Errors` if the safety net or validation rejects a rule. |
| POST | `/API/BondTrafficControl/Rules/Test` | Test an address and user-agent against the submitted rules |
| POST | `/API/BondTrafficControl/Rules/ResetStats` | Reset counters |

### Building

```
MSBuild.exe BondTrafficControl.csproj /p:Configuration=Release
```

This creates `..\packages\BondTrafficControl_<version>_Install.zip`. For a new version, raise the version number in `BondTrafficControl.dnn` and `Properties/AssemblyInfo.cs`, and add to `ReleaseNotes.txt`.

The DNN references are in `_external`.
