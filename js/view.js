/* BondTrafficControl - beheer van de regels die binnenkomend verkeer tegenhouden of doorsturen.
   Alle teksten komen uit App_LocalResources/View(.taal).resx: DNN vult ze via [Resx:...] in view.html in;
   de teksten voor dit script staan daar in <div class="btc-texts"> met een data-key per tekst. */
(function () {
    'use strict';

    var MODULE_FOLDER = 'BondTrafficControl';

    // Taal van de pagina (DNN zet <html lang="nl-NL">)
    var CULTURE = document.documentElement.getAttribute('lang') || navigator.language || 'en-US';

    // Teksten; gevuld door loadTexts(). Ontbreekt een sleutel, dan tonen we de sleutel zelf.
    var TEXTS = {};

    function loadTexts(root) {
        Array.prototype.forEach.call(root.querySelectorAll('.btc-texts [data-key]'), function (node) {
            var text = node.textContent.trim();
            if (text) TEXTS[node.getAttribute('data-key')] = text;
        });
    }

    function t(key) {
        var text = Object.prototype.hasOwnProperty.call(TEXTS, key) ? TEXTS[key] : key;
        var args = Array.prototype.slice.call(arguments, 1);
        return String(text).replace(/\{(\d+)\}/g, function (m, i) {
            return args[i] !== undefined ? args[i] : m;
        });
    }

    var BLOCK_ACTIONS = ['404', '403', '410'];
    var REDIRECT_ACTIONS = ['301', '302'];
    var TARGETS = ['Url', 'UserAgent', 'Host'];

    // Doorsturen kan bij een regel op domein of adres, niet op user-agent
    function actionsFor(target) {
        if (target === 'Host') return REDIRECT_ACTIONS.concat(BLOCK_ACTIONS);
        if (target === 'Url') return BLOCK_ACTIONS.concat(REDIRECT_ACTIONS);
        return BLOCK_ACTIONS;
    }

    function isRedirect(action) {
        return action === '301' || action === '302';
    }

    function actionLabel(action) { return t('Action.' + action); }
    function targetLabel(target) { return t('Target.' + target); }

    // =====================================================================
    // API
    // =====================================================================

    // Site root (bv. "/" of "/submap/") uit het verborgen DNN-veld __dnnVariable
    function getSiteRoot() {
        try {
            var field = document.getElementById('__dnnVariable');
            if (field && field.value) {
                var vars = JSON.parse(field.value.replace(/`/g, '"'));
                if (vars.sf_siteRoot) return vars.sf_siteRoot;
            }
        } catch (e) { /* val terug op "/" */ }
        return '/';
    }

    function getAntiForgeryToken() {
        var input = document.querySelector('input[name="__RequestVerificationToken"]');
        return input ? input.value : '';
    }

    /** path: bv. "Rules/Get" */
    function api(ctx, method, path, body) {
        return fetch(getSiteRoot() + 'API/' + MODULE_FOLDER + '/' + path, {
            method: method,
            credentials: 'same-origin',
            headers: {
                'Accept': 'application/json',
                'Content-Type': 'application/json',
                'ModuleId': ctx.moduleId,
                'TabId': ctx.tabId,
                'RequestVerificationToken': getAntiForgeryToken(),
                'X-BTC-Culture': CULTURE
            },
            body: body === undefined ? undefined : JSON.stringify(body)
        }).then(function (response) {
            return response.json().catch(function () { return {}; }).then(function (data) {
                if (!response.ok) {
                    var error = new Error(data.Message || ('HTTP ' + response.status));
                    error.status = response.status;
                    error.errors = data.Errors || [];
                    throw error;
                }
                return data;
            });
        });
    }

    // =====================================================================
    // Hulpfuncties
    // =====================================================================

    function el(tag, className, text) {
        var node = document.createElement(tag);
        if (className) node.className = className;
        if (text !== undefined && text !== null) node.textContent = text;
        return node;
    }

    function select(values, labelFn, value) {
        var s = el('select');
        values.forEach(function (v) {
            var opt = el('option', null, labelFn(v));
            opt.value = v;
            if (v === value) opt.selected = true;
            s.appendChild(opt);
        });
        return s;
    }

    function linesOf(text) {
        return String(text || '').split(/\r?\n/).map(function (l) { return l.trim(); }).filter(function (l) { return l.length > 0; });
    }

    function formatDate(iso) {
        if (!iso) return '';
        var d = new Date(iso);
        if (isNaN(d.getTime())) return '';
        try { return d.toLocaleString(CULTURE); } catch (e) { return d.toLocaleString(); }
    }

    function formatNumber(n) {
        try { return Number(n).toLocaleString(CULTURE); } catch (e) { return String(n); }
    }

    // =====================================================================
    // Beheerscherm
    // =====================================================================

    function init(root) {
        var ctx = {
            moduleId: root.getAttribute('data-btc-moduleid'),
            tabId: root.getAttribute('data-btc-tabid')
        };
        var state = { rules: [], settings: {}, stats: {}, dirty: false };

        var q = function (sel) { return root.querySelector(sel); };
        var listEl = q('.btc-rules');
        var messageEl = q('.btc-message');
        var dirtyEl = q('.btc-dirty');

        function showMessage(kind, text, items) {
            messageEl.hidden = !text;
            messageEl.className = 'btc-message btc-message-' + kind;
            messageEl.textContent = text || '';
            if (items && items.length) {
                var ul = el('ul');
                items.forEach(function (i) { ul.appendChild(el('li', null, i)); });
                messageEl.appendChild(ul);
            }
            // Melding staat boven de knoppen; schuif hem zo nodig in beeld
            if (text && messageEl.scrollIntoView) {
                messageEl.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
            }
        }

        function setDirty(dirty) {
            state.dirty = dirty;
            dirtyEl.hidden = !dirty;
        }

        function load(data) {
            state.rules = data.Rules || [];
            state.settings = data.Settings || { LogEnabled: true, LogFullIp: false };
            state.stats = data.Stats || {};
            render();
            renderSettings();
            setDirty(false);
        }

        function renderSettings() {
            var enabled = q('.btc-log-enabled');
            var fullIp = q('.btc-log-fullip');
            enabled.checked = !!state.settings.LogEnabled;
            fullIp.checked = !!state.settings.LogFullIp;
            fullIp.disabled = !enabled.checked;
        }

        function render() {
            listEl.innerHTML = '';
            if (!state.rules.length) {
                listEl.appendChild(el('p', 'btc-hint', t('List.Empty')));
            }
            state.rules.forEach(function (rule, index) {
                listEl.appendChild(renderRule(rule, index));
            });
        }

        function renderRule(rule, index) {
            var card = el('div', 'btc-rule' + (rule.Enabled ? '' : ' btc-rule-off'));

            // Kopregel: aan/uit, naam, volgorde, verwijderen
            var head = el('div', 'btc-rule-head');

            var enabledLabel = el('label', 'btc-switch');
            var enabled = el('input');
            enabled.type = 'checkbox';
            enabled.checked = !!rule.Enabled;
            enabled.title = t('Rule.EnabledTitle');
            enabled.addEventListener('change', function () {
                rule.Enabled = enabled.checked;
                card.classList.toggle('btc-rule-off', !rule.Enabled);
                setDirty(true);
            });
            enabledLabel.appendChild(enabled);
            enabledLabel.appendChild(el('span', null, t('Rule.Enabled')));
            head.appendChild(enabledLabel);

            var name = el('input', 'btc-rule-name');
            name.type = 'text';
            name.placeholder = t('Rule.NamePlaceholder');
            name.value = rule.Name || '';
            name.addEventListener('input', function () { rule.Name = name.value; setDirty(true); });
            head.appendChild(name);

            head.appendChild(iconButton('↑', t('Rule.MoveUp'), index === 0, function () { move(index, -1); }));
            head.appendChild(iconButton('↓', t('Rule.MoveDown'), index === state.rules.length - 1, function () { move(index, 1); }));
            head.appendChild(iconButton('✕', t('Rule.Delete'), false, function () {
                if (!confirm(t('Rule.ConfirmDelete', rule.Name || t('Rule.NoName')))) return;
                state.rules.splice(index, 1);
                render();
                setDirty(true);
            }));
            card.appendChild(head);

            // Instellingen
            var settings = el('div', 'btc-rule-settings');

            var targetWrap = el('label', null, t('Rule.Target') + ' ');
            var target = select(TARGETS, targetLabel, rule.Target || 'Url');
            target.addEventListener('change', function () {
                rule.Target = target.value;
                var allowed = actionsFor(rule.Target);
                if (allowed.indexOf(rule.Action) < 0) rule.Action = allowed[0];
                card.replaceWith(renderRule(rule, index));
                setDirty(true);
            });
            targetWrap.appendChild(target);
            settings.appendChild(targetWrap);

            var actionWrap = el('label', null, t('Rule.Action') + ' ');
            var action = select(actionsFor(rule.Target), actionLabel, rule.Action || '404');
            action.addEventListener('change', function () {
                rule.Action = action.value;
                redirectWrap.hidden = !isRedirect(rule.Action);
                setDirty(true);
            });
            actionWrap.appendChild(action);
            settings.appendChild(actionWrap);

            var stat = state.stats[rule.Id];
            var redirecting = isRedirect(rule.Action);
            var statText = stat && stat.Hits
                ? t(redirecting ? 'Stat.Redirected' : 'Stat.Blocked', formatNumber(stat.Hits), formatDate(stat.LastHitUtc))
                : t(redirecting ? 'Stat.NeverRedirected' : 'Stat.NeverBlocked');
            settings.appendChild(el('span', 'btc-stat', statText));
            card.appendChild(settings);

            // Doeladres bij doorsturen
            var redirectWrap = el('label', 'btc-field btc-redirect');
            redirectWrap.appendChild(el('span', null, t(rule.Target === 'Host' ? 'Redirect.LabelHost' : 'Redirect.LabelUrl')));
            var redirect = el('input');
            redirect.type = 'text';
            redirect.placeholder = t(rule.Target === 'Host' ? 'Redirect.PlaceholderHost' : 'Redirect.PlaceholderUrl');
            redirect.value = rule.RedirectUrl || '';
            redirect.addEventListener('input', function () { rule.RedirectUrl = redirect.value; setDirty(true); });
            redirectWrap.appendChild(redirect);
            redirectWrap.hidden = !isRedirect(rule.Action);
            card.appendChild(redirectWrap);

            // Patronen, uitzonderingen en domeinen
            var fields = el('div', 'btc-rule-fields');
            fields.appendChild(textField(t(rule.Target === 'Host' ? 'Field.Domains' : 'Field.Patterns'),
                rule.Patterns, function (lines) { rule.Patterns = lines; }));
            fields.appendChild(textField(t('Field.Exceptions'), rule.Exceptions, function (lines) { rule.Exceptions = lines; }));
            if (rule.Target !== 'Host') {
                var hostsField = textField(t('Field.Hosts'), rule.Hosts, function (lines) { rule.Hosts = lines; });
                hostsField.classList.add('btc-hosts');
                fields.appendChild(hostsField);
            }
            card.appendChild(fields);

            return card;
        }

        function textField(label, lines, onChange) {
            var wrap = el('label', 'btc-field');
            wrap.appendChild(el('span', null, label));
            var area = el('textarea');
            area.rows = Math.min(12, Math.max(3, (lines || []).length + 1));
            area.spellcheck = false;
            area.value = (lines || []).join('\n');
            area.addEventListener('input', function () { onChange(linesOf(area.value)); setDirty(true); });
            wrap.appendChild(area);
            return wrap;
        }

        function iconButton(text, title, disabled, onClick) {
            var b = el('button', 'btc-icon', text);
            b.type = 'button';
            b.title = title;
            b.setAttribute('aria-label', title);
            b.disabled = disabled;
            b.addEventListener('click', onClick);
            return b;
        }

        function move(index, delta) {
            var rule = state.rules.splice(index, 1)[0];
            state.rules.splice(index + delta, 0, rule);
            render();
            setDirty(true);
        }

        function busy(button, promise) {
            button.disabled = true;
            return promise.then(function (r) { button.disabled = false; return r; },
                function (e) { button.disabled = false; throw e; });
        }

        // Instellingen
        q('.btc-log-enabled').addEventListener('change', function (e) {
            state.settings.LogEnabled = e.target.checked;
            q('.btc-log-fullip').disabled = !e.target.checked;
            setDirty(true);
        });
        q('.btc-log-fullip').addEventListener('change', function (e) {
            state.settings.LogFullIp = e.target.checked;
            setDirty(true);
        });

        // Knoppen
        q('[data-btc="add"]').addEventListener('click', function () {
            state.rules.push({ Id: '', Name: '', Enabled: true, Target: 'Url', Action: '404', RedirectUrl: '', Patterns: [], Exceptions: [], Hosts: [] });
            render();
            setDirty(true);
            var names = listEl.querySelectorAll('.btc-rule-name');
            if (names.length) names[names.length - 1].focus();
        });

        q('[data-btc="save"]').addEventListener('click', function (e) {
            busy(e.target, api(ctx, 'POST', 'Rules/Save', { Rules: state.rules, Settings: state.settings })).then(function (data) {
                load(data);
                showMessage('ok', t('Msg.Saved'));
            }).catch(function (err) {
                showMessage('error', err.message, err.errors);
            });
        });

        q('[data-btc="reset-stats"]').addEventListener('click', function (e) {
            if (!confirm(t('Msg.ConfirmReset'))) return;
            busy(e.target, api(ctx, 'POST', 'Rules/ResetStats')).then(function (data) {
                state.stats = data.Stats || {};
                render();
            }).catch(function (err) { showMessage('error', err.message); });
        });

        q('[data-btc="test"]').addEventListener('click', function (e) {
            var resultEl = q('.btc-test-result');
            var ua = q('.btc-test-ua').value.trim() || navigator.userAgent;
            busy(e.target, api(ctx, 'POST', 'Rules/Test', {
                Rules: state.rules,
                Url: q('.btc-test-url').value,
                UserAgent: ua
            })).then(function (r) {
                var tested = ' ' + t('Test.Tested', r.Host, r.Path);
                resultEl.className = 'btc-test-result ' + (r.Matched ? 'btc-blocked' : 'btc-allowed');
                if (!r.Matched) {
                    resultEl.textContent = t('Test.Allowed') + tested;
                } else if (r.RedirectLocation) {
                    resultEl.textContent = t('Test.Redirected', r.RuleName, actionLabel(r.Action), r.RedirectLocation) + tested;
                } else {
                    resultEl.textContent = t('Test.Blocked', r.RuleName, actionLabel(r.Action)) + tested;
                }
                if (r.Errors && r.Errors.length) {
                    var ul = el('ul');
                    r.Errors.forEach(function (x) { ul.appendChild(el('li', null, x)); });
                    resultEl.appendChild(ul);
                }
            }).catch(function (err) { resultEl.textContent = err.message; });
        });

        window.addEventListener('beforeunload', function (e) {
            if (state.dirty) { e.preventDefault(); e.returnValue = ''; }
        });

        // Starten
        loadTexts(root);
        api(ctx, 'GET', 'Rules/Get').then(function (data) {
            load(data);
            ['.btc-toolbar', '.btc-settings', '.btc-test', '.btc-help', '.btc-examples'].forEach(function (s) { q(s).hidden = false; });
        }).catch(function (err) {
            showMessage('error', err.status === 401 || err.status === 403
                ? t('Msg.HostOnly')
                : t('Msg.LoadFailed', err.message));
        });
    }

    function start() {
        var roots = document.querySelectorAll('.btc[data-btc-moduleid]');
        for (var i = 0; i < roots.length; i++) init(roots[i]);
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', start);
    } else {
        start();
    }
})();
