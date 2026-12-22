(function () {
    'use strict';

    const NAV_ATTR = 'data-anime-calendar-nav';
    const PANEL_ATTR = 'data-anime-calendar-panel';
    const ROUTE_HASH = '#/home?animeCalendar=1';
    const ACTIVE_MAIN_CLASS = 'ac-modern-active';

    const SEERR_STATUS = {
        2: { text: 'In attesa', cls: 'ac-seerr-pending' },
        3: { text: 'Richiesto', cls: 'ac-seerr-processing' },
        4: { text: 'Parziale', cls: 'ac-seerr-partial' },
        5: { text: 'Disponibile', cls: 'ac-seerr-available' }
    };

    const state = {
        config: {
            tabTitle: 'Anime Calendar',
            tabPosition: 'afterSeerrFin',
            showUndeterminedSection: true,
            defaultLanguageFilter: 'all',
            enableSeerrStatusBadges: true,
            animeUnityBaseUrl: 'https://animeunity.cv',
            hasSeerrBackend: false
        },
        configLoaded: false,
        configPromise: null,
        calendar: null,
        loading: false,
        selectedDay: 'all',
        langFilter: 'all',
        searchQuery: '',
        busyAnimeIds: {},
        modalEl: null,
        modalEscHandler: null,
        observer: null
    };

    function escapeHtml(value) {
        return String(value == null ? '' : value)
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
    }

    function isCalendarRoute() {
        const hash = String(window.location.hash || '');
        const qIdx = hash.indexOf('?');
        if (qIdx === -1) {
            return false;
        }
        const params = new URLSearchParams(hash.slice(qIdx + 1));
        return params.get('animeCalendar') === '1';
    }

    function fetchJson(path, options) {
        const opts = Object.assign({
            url: ApiClient.getUrl(path),
            type: 'GET',
            dataType: 'json'
        }, options || {});
        return ApiClient.ajax(opts);
    }

    function loadClientConfig() {
        if (state.configLoaded) {
            return Promise.resolve(state.config);
        }
        if (state.configPromise) {
            return state.configPromise;
        }
        state.configPromise = fetchJson('AnimeCalendar/client-config')
            .then(function (cfg) {
                if (cfg) {
                    state.config = Object.assign({}, state.config, cfg);
                    state.langFilter = state.config.defaultLanguageFilter || 'all';
                }
                state.configLoaded = true;
                return state.config;
            })
            .catch(function () {
                return state.config;
            })
            .finally(function () {
                state.configPromise = null;
            });
        return state.configPromise;
    }

    function insertNavLink(nav, node, position, isDrawer) {
        const children = Array.from(nav.children);
        const targetPos = position || 'afterSeerrFin';

        if (targetPos === 'afterFavorites') {
            const fav = nav.querySelector('a[href^="#/home?tab=1"]');
            const anchor = fav ? (isDrawer ? fav.closest('li') || fav : fav) : null;
            if (anchor && anchor.parentElement === nav) {
                anchor.insertAdjacentElement('afterend', node);
                return;
            }
        }

        if (targetPos === 'afterSeerrFin') {
            const sfLinks = nav.querySelectorAll('a[data-seerrfin-runtime-nav], a[href*="seerrfinTab="]');
            if (sfLinks.length > 0) {
                const lastSf = sfLinks[sfLinks.length - 1];
                const anchor = isDrawer ? lastSf.closest('li') || lastSf : lastSf;
                if (anchor && anchor.parentElement === nav) {
                    anchor.insertAdjacentElement('afterend', node);
                    return;
                }
            }
        }

        if (targetPos === 'beforeMore' || targetPos === 'afterSeerrFin') {
            const moreEl = children.find(function (el) {
                const txt = (el.textContent || '').trim().toLowerCase();
                return el.matches('button') && (txt === 'altro' || txt === 'more' || !!el.querySelector('[data-testid="KeyboardArrowDownIcon"], .expand_more'));
            });
            if (moreEl) {
                nav.insertBefore(node, moreEl);
                return;
            }
        }

        nav.appendChild(node);
    }

    function buildModernNavNode(templateLink, isDrawer, title) {
        const link = templateLink.cloneNode(false);
        link.removeAttribute('id');
        link.removeAttribute('data-sleekfin-current');
        link.removeAttribute('data-sleekfin-header-link');
        link.removeAttribute('data-seerrfin-runtime-nav');
        link.removeAttribute('aria-current');
        link.setAttribute('href', ROUTE_HASH);
        link.setAttribute(NAV_ATTR, 'true');
        link.classList.remove('active', 'Mui-selected');

        const templateIconWrap = isDrawer
            ? templateLink.querySelector('.MuiListItemIcon-root')
            : templateLink.firstElementChild;
        const iconWrap = templateIconWrap ? templateIconWrap.cloneNode(false) : document.createElement('span');
        const icon = document.createElement('span');
        icon.className = 'material-icons notranslate MuiIcon-root MuiIcon-fontSizeMedium ac-nav-icon';
        icon.setAttribute('aria-hidden', 'true');
        icon.textContent = 'calendar_month';
        iconWrap.appendChild(icon);
        link.appendChild(iconWrap);

        if (isDrawer) {
            const templateTextWrap = templateLink.querySelector('.MuiListItemText-root');
            const textWrap = templateTextWrap ? templateTextWrap.cloneNode(false) : document.createElement('div');
            const span = document.createElement('span');
            span.className = 'MuiTypography-root MuiTypography-body1 MuiListItemText-primary';
            span.textContent = title;
            textWrap.appendChild(span);
            link.appendChild(textWrap);

            const li = templateLink.parentElement ? templateLink.parentElement.cloneNode(false) : document.createElement('li');
            li.setAttribute(NAV_ATTR, 'true');
            li.appendChild(link);
            return li;
        }

        const labelSpan = document.createElement('span');
        labelSpan.className = 'ac-nav-label';
        labelSpan.textContent = title;
        link.appendChild(labelSpan);
        return link;
    }

    function ensureModernNavLinks() {
        const title = state.config.tabTitle || 'Anime Calendar';
        const pos = state.config.tabPosition || 'afterSeerrFin';
        const navs = document.querySelectorAll('header.MuiAppBar-root .MuiToolbar-root > .MuiStack-root, .MuiDrawer-paper ul.MuiList-root');

        navs.forEach(function (nav) {
            const isDrawer = nav.matches('ul');
            const existing = nav.querySelector('[' + NAV_ATTR + ']');
            const templateLink = nav.querySelector('a[href^="#/home?tab=1"]') || nav.querySelector('a[href^="#/home"]');
            if (!templateLink) {
                return;
            }

            if (existing) {
                const labelEl = existing.querySelector('.ac-nav-label, .MuiListItemText-primary');
                if (labelEl && labelEl.textContent !== title) {
                    labelEl.textContent = title;
                }
                return;
            }

            const node = buildModernNavNode(templateLink, isDrawer, title);
            insertNavLink(nav, node, pos, isDrawer);
        });
    }

    function ensureLegacyNavLink() {
        if (document.querySelector('header.MuiAppBar-root')) {
            return;
        }
        const slider = document.querySelector('.headerTabs .emby-tabs-slider');
        if (!slider || slider.querySelector('[' + NAV_ATTR + ']')) {
            return;
        }

        const btn = document.createElement('button');
        btn.type = 'button';
        btn.setAttribute('is', 'emby-button');
        btn.setAttribute(NAV_ATTR, 'true');
        btn.className = 'emby-tab-button';
        btn.innerHTML = '<div class="emby-button-foreground">' + escapeHtml(state.config.tabTitle || 'Anime Calendar') + '</div>';
        btn.addEventListener('click', function (e) {
            e.preventDefault();
            e.stopPropagation();
            window.location.hash = ROUTE_HASH;
            syncRouteState();
        });
        slider.appendChild(btn);
    }

    function syncNavActiveState(active) {
        document.querySelectorAll('a[' + NAV_ATTR + '], button[' + NAV_ATTR + ']').forEach(function (el) {
            el.classList.toggle('ac-nav-active', active);
            el.classList.toggle('emby-tab-button-active', active && el.classList.contains('emby-tab-button'));
            if (active) {
                el.setAttribute('aria-current', 'page');
            } else {
                el.removeAttribute('aria-current');
            }
        });
    }

    function getOrCreatePanel() {
        const main = document.querySelector('main') || document.querySelector('.mainAnimatedPages');
        if (!main) {
            return null;
        }

        let panel = main.querySelector(':scope > [' + PANEL_ATTR + ']');
        if (!panel) {
            panel = document.createElement('div');
            panel.setAttribute(PANEL_ATTR, 'true');
            panel.className = 'ac-modern-panel padded-bottom-page';
            main.appendChild(panel);
        }
        return { main: main, panel: panel };
    }

    function syncRouteState() {
        const active = isCalendarRoute();
        syncNavActiveState(active);

        const main = document.querySelector('main') || document.querySelector('.mainAnimatedPages');
        if (!main) {
            return;
        }

        if (active) {
            const pair = getOrCreatePanel();
            if (!pair) {
                return;
            }
            // Hide SeerrFin modern panel if user navigated directly from a SeerrFin tab.
            pair.main.classList.remove('seerrfin-modern-active');
            pair.main.querySelectorAll(':scope > [data-seerrfin-modern-panel]').forEach(function (sfPanel) {
                sfPanel.classList.remove('is-active');
            });

            pair.main.classList.add(ACTIVE_MAIN_CLASS);
            pair.panel.classList.add('is-active');

            if (!state.calendar && !state.loading) {
                loadCalendar(false);
            } else if (state.calendar) {
                renderCalendar(pair.panel);
            }
        } else {
            main.classList.remove(ACTIVE_MAIN_CLASS);
            main.querySelectorAll(':scope > [' + PANEL_ATTR + ']').forEach(function (panel) {
                panel.classList.remove('is-active');
            });
        }
    }

    function loadCalendar(forceRefresh) {
        if (state.loading) {
            return;
        }
        state.loading = true;
        const pair = getOrCreatePanel();
        if (pair) {
            renderLoading(pair.panel);
        }

        const qs = forceRefresh ? '?refresh=true' : '';
        fetchJson('AnimeCalendar/calendar' + qs)
            .then(function (data) {
                state.calendar = data;
                if (state.selectedDay !== 'all' && data && Array.isArray(data.Days || data.days)) {
                    const days = data.Days || data.days;
                    if (!days.some(function (d) { return (d.Key || d.key) === state.selectedDay; })) {
                        state.selectedDay = 'all';
                    }
                }
            })
            .catch(function (err) {
                console.warn('AnimeCalendar • Errore caricamento calendario:', err);
                const msg = (err && err.responseJSON && err.responseJSON.message) || 'Impossibile caricare il calendario da AnimeUnity.';
                if (pair) {
                    renderError(pair.panel, msg);
                }
                state.calendar = null;
            })
            .finally(function () {
                state.loading = false;
                const latest = getOrCreatePanel();
                if (latest && isCalendarRoute() && state.calendar) {
                    renderCalendar(latest.panel);
                }
            });
    }

    function formatTime(isoStr) {
        if (!isoStr) {
            return '';
        }
        const d = new Date(isoStr);
        if (isNaN(d.getTime())) {
            return '';
        }
        return d.toLocaleTimeString('it-IT', { hour: '2-digit', minute: '2-digit' });
    }

    function formatFetchedAt(isoStr) {
        if (!isoStr) {
            return '';
        }
        const d = new Date(isoStr);
        if (isNaN(d.getTime())) {
            return '';
        }
        return d.toLocaleString('it-IT', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' });
    }

    function getField(obj, pascal, camel) {
        if (!obj) {
            return undefined;
        }
        return obj[pascal] !== undefined ? obj[pascal] : obj[camel];
    }

    function getVisibleDays() {
        const cal = state.calendar;
        if (!cal) {
            return [];
        }
        const rawDays = getField(cal, 'Days', 'days') || [];
        return rawDays.filter(function (day) {
            const isUndet = !!getField(day, 'IsUndetermined', 'isUndetermined');
            if (isUndet && !state.config.showUndeterminedSection) {
                return false;
            }
            return true;
        });
    }

    function filterEntries(entries) {
        const q = state.searchQuery.trim().toLowerCase();
        return (entries || []).filter(function (entry) {
            const isDub = !!getField(entry, 'IsDub', 'isDub');
            if (state.langFilter === 'dub' && !isDub) {
                return false;
            }
            if (state.langFilter === 'sub' && isDub) {
                return false;
            }
            if (q) {
                const title = String(getField(entry, 'Title', 'title') || '').toLowerCase();
                if (title.indexOf(q) === -1) {
                    return false;
                }
            }
            return true;
        });
    }

    function renderLoading(panel) {
        panel.innerHTML =
            '<div class="ac-container">'
            + '<div class="ac-hero">'
            + '<div class="ac-title-wrap"><h1 class="ac-title">' + escapeHtml(state.config.tabTitle || 'Anime Calendar') + '</h1></div>'
            + '</div>'
            + '<div class="ac-loading">'
            + '<div class="ac-spinner"></div>'
            + '<span>Caricamento calendario AnimeUnity...</span>'
            + '</div>'
            + '</div>';
    }

    function renderError(panel, message) {
        panel.innerHTML =
            '<div class="ac-container">'
            + '<div class="ac-hero">'
            + '<div class="ac-title-wrap"><h1 class="ac-title">' + escapeHtml(state.config.tabTitle || 'Anime Calendar') + '</h1></div>'
            + '</div>'
            + '<div class="ac-error">'
            + '<span class="material-icons ac-error-icon">error_outline</span>'
            + '<div class="ac-error-text">' + escapeHtml(message) + '</div>'
            + '<button type="button" class="ac-btn ac-btn-primary" data-ac-retry="true">Riprova</button>'
            + '</div>'
            + '</div>';

        const retryBtn = panel.querySelector('[data-ac-retry]');
        if (retryBtn) {
            retryBtn.addEventListener('click', function () {
                loadCalendar(true);
            });
        }
    }

    function buildEntryCard(entry) {
        const animeId = getField(entry, 'AnimeId', 'animeId');
        const title = getField(entry, 'Title', 'title') || 'Senza titolo';
        const posterUrl = getField(entry, 'PosterUrl', 'posterUrl');
        const posterFallback = getField(entry, 'PosterFallbackUrl', 'posterFallbackUrl');
        const posterColor = getField(entry, 'PosterColor', 'posterColor') || '#1f2937';
        const isDub = !!getField(entry, 'IsDub', 'isDub');
        const isAired = !!getField(entry, 'IsAired', 'isAired');
        const isLate = !!getField(entry, 'IsLate', 'isLate');
        const isNextAiring = !!getField(entry, 'IsNextAiring', 'isNextAiring');
        const pausedUntil = getField(entry, 'PausedUntil', 'pausedUntil');
        const releaseTime = getField(entry, 'ReleaseTime', 'releaseTime');
        const nextEp = getField(entry, 'NextEpisodeNumber', 'nextEpisodeNumber');
        const seerrStatus = getField(entry, 'SeerrStatus', 'seerrStatus');

        const card = document.createElement('div');
        card.className = 'ac-card' + (isNextAiring ? ' ac-card-next' : '');
        card.setAttribute('role', 'button');
        card.setAttribute('tabindex', '0');
        card.setAttribute('data-anime-id', String(animeId));

        if (state.busyAnimeIds[animeId]) {
            card.classList.add('ac-card-busy');
        }

        const posterWrap = document.createElement('div');
        posterWrap.className = 'ac-poster-wrap';
        posterWrap.style.backgroundColor = posterColor;

        const fallbackText = document.createElement('div');
        fallbackText.className = 'ac-poster-fallback';
        fallbackText.textContent = title;
        posterWrap.appendChild(fallbackText);

        const candidates = [];
        if (posterUrl) {
            candidates.push(posterUrl);
        }
        if (posterFallback && posterFallback !== posterUrl) {
            candidates.push(posterFallback);
        }
        if (posterUrl) {
            candidates.push(ApiClient.getUrl('AnimeCalendar/image?url=' + encodeURIComponent(posterUrl)));
        }

        if (candidates.length > 0) {
            let idx = 0;
            const img = document.createElement('img');
            img.className = 'ac-poster-img';
            img.loading = 'lazy';
            img.alt = title;
            img.src = candidates[0];
            img.addEventListener('error', function () {
                idx++;
                if (idx < candidates.length) {
                    img.src = candidates[idx];
                } else {
                    img.remove();
                }
            });
            posterWrap.appendChild(img);
        }

        // Top-left badge (time / aired / late / paused)
        const leftBadgeWrap = document.createElement('div');
        leftBadgeWrap.className = 'ac-badges-left';

        const timeLabel = formatTime(releaseTime);
        if (pausedUntil) {
            const b = document.createElement('span');
            b.className = 'ac-badge ac-badge-paused';
            b.textContent = 'In pausa';
            leftBadgeWrap.appendChild(b);
        } else if (isAired) {
            const b = document.createElement('span');
            b.className = 'ac-badge ac-badge-aired';
            b.textContent = 'Uscito';
            leftBadgeWrap.appendChild(b);
        } else if (isLate) {
            const b = document.createElement('span');
            b.className = 'ac-badge ac-badge-late';
            b.textContent = timeLabel ? timeLabel + ' · Ritardo' : 'In ritardo';
            leftBadgeWrap.appendChild(b);
        } else if (timeLabel) {
            const b = document.createElement('span');
            b.className = 'ac-badge ac-badge-time';
            b.textContent = timeLabel;
            leftBadgeWrap.appendChild(b);
        }

        posterWrap.appendChild(leftBadgeWrap);

        // Top-right badge (DUB / SUB + optional Seerr status)
        const rightBadgeWrap = document.createElement('div');
        rightBadgeWrap.className = 'ac-badges-right';

        const langBadge = document.createElement('span');
        langBadge.className = 'ac-badge ' + (isDub ? 'ac-badge-dub' : 'ac-badge-sub');
        langBadge.textContent = isDub ? 'DUB ITA' : 'SUB';
        rightBadgeWrap.appendChild(langBadge);

        if (state.config.enableSeerrStatusBadges && seerrStatus && SEERR_STATUS[seerrStatus]) {
            const sb = document.createElement('span');
            sb.className = 'ac-badge ac-seerr-badge ' + SEERR_STATUS[seerrStatus].cls;
            sb.textContent = SEERR_STATUS[seerrStatus].text;
            rightBadgeWrap.appendChild(sb);
        }

        posterWrap.appendChild(rightBadgeWrap);

        // Bottom-left episode pill
        if (nextEp && !isAired) {
            const epBadge = document.createElement('span');
            epBadge.className = 'ac-ep-pill';
            epBadge.textContent = 'Ep. ' + nextEp;
            posterWrap.appendChild(epBadge);
        }

        // Hover overlay
        const overlay = document.createElement('div');
        overlay.className = 'ac-card-overlay';
        overlay.innerHTML =
            '<span class="ac-overlay-btn">'
            + '<span class="material-icons">' + (seerrStatus === 5 ? 'play_arrow' : 'add') + '</span>'
            + '</span>'
            + '<span class="ac-overlay-label">' + (seerrStatus === 5 ? 'Apri in Seerr' : 'Richiedi su Seerr') + '</span>';
        posterWrap.appendChild(overlay);

        // Loading spinner overlay while resolving
        const busyOverlay = document.createElement('div');
        busyOverlay.className = 'ac-card-busy-overlay';
        busyOverlay.innerHTML = '<div class="ac-spinner ac-spinner-sm"></div>';
        posterWrap.appendChild(busyOverlay);

        const body = document.createElement('div');
        body.className = 'ac-card-body';

        const titleEl = document.createElement('div');
        titleEl.className = 'ac-card-title';
        titleEl.textContent = title;
        titleEl.title = title;
        body.appendChild(titleEl);

        const metaParts = [];
        if (nextEp && !isAired) {
            metaParts.push('Prossimo ep. ' + nextEp);
        } else if (isAired) {
            metaParts.push('Disponibile');
        }
        if (isDub) {
            metaParts.push('Doppiato');
        }
        if (metaParts.length > 0) {
            const metaEl = document.createElement('div');
            metaEl.className = 'ac-card-meta';
            metaEl.textContent = metaParts.join(' · ');
            body.appendChild(metaEl);
        }

        card.appendChild(posterWrap);
        card.appendChild(body);

        function triggerOpen(e) {
            e.preventDefault();
            e.stopPropagation();
            handleAnimeClick(entry, card);
        }

        card.addEventListener('click', triggerOpen);
        card.addEventListener('keydown', function (e) {
            if (e.key === 'Enter' || e.key === ' ') {
                triggerOpen(e);
            }
        });

        return card;
    }

    function renderCalendar(panel) {
        const cal = state.calendar;
        if (!cal) {
            renderLoading(panel);
            return;
        }

        const visibleDays = getVisibleDays();
        const sourceBase = getField(cal, 'SourceBaseUrl', 'sourceBaseUrl') || state.config.animeUnityBaseUrl || '';
        const fetchedAt = formatFetchedAt(getField(cal, 'FetchedAtUtc', 'fetchedAtUtc'));
        const warning = getField(cal, 'Warning', 'warning');
        const totalCount = getField(cal, 'TotalCount', 'totalCount') || 0;

        let activeFocusId = null;
        if (document.activeElement && panel.contains(document.activeElement)) {
            activeFocusId = document.activeElement.getAttribute('data-ac-focus');
        }
        const selStart = activeFocusId === 'search' ? document.activeElement.selectionStart : null;

        const container = document.createElement('div');
        container.className = 'ac-container';

        // Header
        const hero = document.createElement('div');
        hero.className = 'ac-hero';

        const titleWrap = document.createElement('div');
        titleWrap.className = 'ac-title-wrap';
        titleWrap.innerHTML =
            '<h1 class="ac-title">' + escapeHtml(state.config.tabTitle || 'Anime Calendar') + '</h1>'
            + '<div class="ac-subtitle">'
            + escapeHtml(totalCount + ' anime')
            + (sourceBase ? ' · Fonte: <a class="ac-source-link" href="' + escapeHtml(sourceBase + '/calendar') + '" target="_blank" rel="noopener noreferrer">' + escapeHtml(sourceBase.replace(/^https?:\/\//, '')) + '</a>' : '')
            + (fetchedAt ? ' · Aggiornato ' + escapeHtml(fetchedAt) : '')
            + '</div>';

        const actions = document.createElement('div');
        actions.className = 'ac-actions';

        const searchWrap = document.createElement('div');
        searchWrap.className = 'ac-search-wrap';
        searchWrap.innerHTML = '<span class="material-icons ac-search-icon">search</span>';
        const searchInput = document.createElement('input');
        searchInput.type = 'search';
        searchInput.className = 'ac-search-input';
        searchInput.placeholder = 'Cerca nel calendario...';
        searchInput.value = state.searchQuery;
        searchInput.setAttribute('data-ac-focus', 'search');
        searchInput.addEventListener('input', function () {
            state.searchQuery = searchInput.value;
            renderCalendar(panel);
        });
        searchWrap.appendChild(searchInput);

        const langGroup = document.createElement('div');
        langGroup.className = 'ac-pill-group';
        [
            { id: 'all', label: 'Tutti' },
            { id: 'sub', label: 'SUB' },
            { id: 'dub', label: 'DUB ITA' }
        ].forEach(function (opt) {
            const btn = document.createElement('button');
            btn.type = 'button';
            btn.className = 'ac-pill' + (state.langFilter === opt.id ? ' is-active' : '');
            btn.textContent = opt.label;
            btn.addEventListener('click', function () {
                state.langFilter = opt.id;
                renderCalendar(panel);
            });
            langGroup.appendChild(btn);
        });

        const refreshBtn = document.createElement('button');
        refreshBtn.type = 'button';
        refreshBtn.className = 'ac-btn ac-btn-ghost';
        refreshBtn.title = 'Aggiorna da AnimeUnity';
        refreshBtn.innerHTML = '<span class="material-icons">refresh</span><span>Aggiorna</span>';
        refreshBtn.addEventListener('click', function () {
            loadCalendar(true);
        });

        actions.appendChild(searchWrap);
        actions.appendChild(langGroup);
        actions.appendChild(refreshBtn);

        hero.appendChild(titleWrap);
        hero.appendChild(actions);
        container.appendChild(hero);

        if (warning) {
            const warnBar = document.createElement('div');
            warnBar.className = 'ac-warning-bar';
            warnBar.innerHTML = '<span class="material-icons">info</span><span>' + escapeHtml(warning) + '</span>';
            container.appendChild(warnBar);
        }

        // Day selector bar
        const dayBar = document.createElement('div');
        dayBar.className = 'ac-day-bar';

        let allFilteredCount = 0;
        const dayFilteredMap = {};
        visibleDays.forEach(function (day) {
            const key = getField(day, 'Key', 'key');
            const filtered = filterEntries(getField(day, 'Entries', 'entries'));
            dayFilteredMap[key] = filtered;
            allFilteredCount += filtered.length;
        });

        const allDayBtn = document.createElement('button');
        allDayBtn.type = 'button';
        allDayBtn.className = 'ac-day-pill' + (state.selectedDay === 'all' ? ' is-active' : '');
        allDayBtn.innerHTML = '<span>Tutti i giorni</span><span class="ac-count">' + allFilteredCount + '</span>';
        allDayBtn.addEventListener('click', function () {
            state.selectedDay = 'all';
            renderCalendar(panel);
        });
        dayBar.appendChild(allDayBtn);

        visibleDays.forEach(function (day) {
            const key = getField(day, 'Key', 'key');
            const label = getField(day, 'Label', 'label');
            const isToday = !!getField(day, 'IsToday', 'isToday');
            const count = (dayFilteredMap[key] || []).length;

            const btn = document.createElement('button');
            btn.type = 'button';
            btn.className = 'ac-day-pill'
                + (isToday ? ' is-today' : '')
                + (state.selectedDay === key ? ' is-active' : '');
            btn.innerHTML = '<span>' + escapeHtml(label) + '</span><span class="ac-count">' + count + '</span>';
            btn.addEventListener('click', function () {
                state.selectedDay = key;
                renderCalendar(panel);
            });
            dayBar.appendChild(btn);
        });

        container.appendChild(dayBar);

        // Day sections
        const sectionsToRender = state.selectedDay === 'all'
            ? visibleDays
            : visibleDays.filter(function (d) { return getField(d, 'Key', 'key') === state.selectedDay; });

        let renderedAny = false;
        sectionsToRender.forEach(function (day) {
            const key = getField(day, 'Key', 'key');
            const label = getField(day, 'Label', 'label');
            const isToday = !!getField(day, 'IsToday', 'isToday');
            const entries = dayFilteredMap[key] || [];
            if (entries.length === 0) {
                return;
            }

            renderedAny = true;
            const section = document.createElement('section');
            section.className = 'ac-day-section' + (isToday ? ' ac-day-today' : '');

            const header = document.createElement('div');
            header.className = 'ac-day-header';
            header.innerHTML =
                '<h2 class="ac-day-title">' + escapeHtml(label) + '</h2>'
                + '<span class="ac-day-count">' + entries.length + (entries.length === 1 ? ' anime' : ' anime') + '</span>';

            const grid = document.createElement('div');
            grid.className = 'ac-grid';
            entries.forEach(function (entry) {
                grid.appendChild(buildEntryCard(entry));
            });

            section.appendChild(header);
            section.appendChild(grid);
            container.appendChild(section);
        });

        if (!renderedAny) {
            const empty = document.createElement('div');
            empty.className = 'ac-empty';
            empty.innerHTML =
                '<span class="material-icons">event_busy</span>'
                + '<div>Nessun anime corrisponde ai filtri selezionati.</div>';
            container.appendChild(empty);
        }

        panel.innerHTML = '';
        panel.appendChild(container);

        if (activeFocusId === 'search') {
            const newInput = panel.querySelector('[data-ac-focus="search"]');
            if (newInput) {
                newInput.focus();
                if (selStart != null) {
                    newInput.setSelectionRange(selStart, selStart);
                }
            }
        }
    }

    function openSeerrFinModal(tmdbId, mediaType) {
        if (window.seerrFinModal && typeof window.seerrFinModal.open === 'function') {
            window.seerrFinModal.open(String(tmdbId), mediaType === 'movie' ? 'movie' : 'tv');
            return true;
        }
        return false;
    }

    function updateEntryCache(animeId, tmdbId, mediaType, seerrStatus) {
        if (!state.calendar) {
            return;
        }
        const days = getField(state.calendar, 'Days', 'days') || [];
        days.forEach(function (day) {
            (getField(day, 'Entries', 'entries') || []).forEach(function (e) {
                if (getField(e, 'AnimeId', 'animeId') === animeId) {
                    e.TmdbId = tmdbId;
                    e.MediaType = mediaType;
                    if (seerrStatus !== undefined) {
                        e.SeerrStatus = seerrStatus;
                    }
                }
            });
        });
    }

    function handleAnimeClick(entry, cardEl) {
        const animeId = getField(entry, 'AnimeId', 'animeId');
        const slug = getField(entry, 'Slug', 'slug') || '';
        const title = getField(entry, 'Title', 'title') || '';
        const anilistHint = getField(entry, 'AnilistIdHint', 'anilistIdHint');
        const knownTmdbId = getField(entry, 'TmdbId', 'tmdbId');
        const knownMediaType = getField(entry, 'MediaType', 'mediaType') || 'tv';

        // Fast path when already mapped and SeerrFin modal is available.
        if (knownTmdbId && openSeerrFinModal(knownTmdbId, knownMediaType)) {
            return;
        }

        if (state.busyAnimeIds[animeId]) {
            return;
        }

        state.busyAnimeIds[animeId] = true;
        if (cardEl) {
            cardEl.classList.add('ac-card-busy');
        }

        const qs =
            'animeId=' + encodeURIComponent(animeId)
            + '&slug=' + encodeURIComponent(slug)
            + '&title=' + encodeURIComponent(title)
            + (anilistHint ? '&anilistId=' + encodeURIComponent(anilistHint) : '');

        fetchJson('AnimeCalendar/resolve?' + qs)
            .then(function (res) {
                const matched = !!getField(res, 'Matched', 'matched');
                const confidence = getField(res, 'Confidence', 'confidence') || 'none';
                const tmdbId = getField(res, 'TmdbId', 'tmdbId');
                const mediaType = getField(res, 'MediaType', 'mediaType') || 'tv';
                const seerrStatus = getField(res, 'SeerrStatus', 'seerrStatus');

                if (matched && tmdbId) {
                    updateEntryCache(animeId, tmdbId, mediaType, seerrStatus);
                }

                // Exact same behavior as JellyCaroselli when match is reliable and SeerrFin modal exists.
                if (matched && confidence === 'high' && tmdbId && openSeerrFinModal(tmdbId, mediaType)) {
                    return;
                }

                openDisambiguationModal(entry, res);
            })
            .catch(function (err) {
                console.warn('AnimeCalendar • Errore risoluzione anime:', err);
                openDisambiguationModal(entry, null);
            })
            .finally(function () {
                delete state.busyAnimeIds[animeId];
                if (cardEl) {
                    cardEl.classList.remove('ac-card-busy');
                }
            });
    }

    function closeModal() {
        if (state.modalEl) {
            state.modalEl.remove();
            state.modalEl = null;
        }
        if (state.modalEscHandler) {
            document.removeEventListener('keydown', state.modalEscHandler);
            state.modalEscHandler = null;
        }
        document.body.style.overflow = '';
    }

    function openDisambiguationModal(entry, resolveRes) {
        closeModal();

        const animeId = getField(entry, 'AnimeId', 'animeId');
        const title = getField(entry, 'Title', 'title') || 'Anime';
        const posterUrl = getField(entry, 'PosterUrl', 'posterUrl');
        const bannerUrl = getField(entry, 'BannerUrl', 'bannerUrl');
        const animeUnityUrl = getField(entry, 'AnimeUnityUrl', 'animeUnityUrl') || '';
        const overview = (resolveRes && getField(resolveRes, 'Overview', 'overview')) || '';
        const candidates = (resolveRes && getField(resolveRes, 'Candidates', 'candidates')) || [];
        const hasSeerrFinModal = !!(window.seerrFinModal && typeof window.seerrFinModal.open === 'function');

        const backdrop = document.createElement('div');
        backdrop.className = 'ac-modal-backdrop';

        const modal = document.createElement('div');
        modal.className = 'ac-modal';
        modal.setAttribute('role', 'dialog');
        modal.setAttribute('aria-modal', 'true');

        const heroBg = bannerUrl ? ' style="background-image:linear-gradient(to top, #12151f 10%, rgba(18,21,31,0.55) 100%),url(\'' + escapeHtml(bannerUrl) + '\')"' : '';

        modal.innerHTML =
            '<div class="ac-modal-hero"' + heroBg + '>'
            + '<button type="button" class="ac-modal-close" aria-label="Chiudi"><span class="material-icons">close</span></button>'
            + '<div class="ac-modal-hero-inner">'
            + (posterUrl ? '<img class="ac-modal-poster" src="' + escapeHtml(posterUrl) + '" alt="' + escapeHtml(title) + '" />' : '')
            + '<div class="ac-modal-info">'
            + '<h2 class="ac-modal-title">' + escapeHtml(title) + '</h2>'
            + '<div class="ac-modal-sub">'
            + (hasSeerrFinModal
                ? 'Seleziona il titolo corrispondente per aprire il modale di SeerrFin.'
                : 'SeerrFin non rilevato: puoi inviare una richiesta diretta a Seerr o cercare manualmente.')
            + '</div>'
            + (overview ? '<p class="ac-modal-overview">' + escapeHtml(overview) + '</p>' : '')
            + (animeUnityUrl ? '<a class="ac-modal-au-link" href="' + escapeHtml(animeUnityUrl) + '" target="_blank" rel="noopener noreferrer"><span class="material-icons">open_in_new</span>Apri su AnimeUnity</a>' : '')
            + '</div>'
            + '</div>'
            + '</div>'
            + '<div class="ac-modal-body">'
            + '<div class="ac-modal-search">'
            + '<input type="search" class="ac-modal-search-input" value="' + escapeHtml(title) + '" placeholder="Cerca manualmente su Seerr / TMDB..." />'
            + '<button type="button" class="ac-btn ac-btn-primary ac-modal-search-btn">Cerca</button>'
            + '</div>'
            + '<div class="ac-modal-status" hidden></div>'
            + '<div class="ac-modal-results"></div>'
            + '</div>';

        backdrop.appendChild(modal);
        document.body.appendChild(backdrop);
        document.body.style.overflow = 'hidden';
        state.modalEl = backdrop;

        state.modalEscHandler = function (e) {
            if (e.key === 'Escape') {
                closeModal();
            }
        };
        document.addEventListener('keydown', state.modalEscHandler);

        backdrop.addEventListener('click', function (e) {
            if (e.target === backdrop) {
                closeModal();
            }
        });
        modal.querySelector('.ac-modal-close').addEventListener('click', closeModal);

        const statusEl = modal.querySelector('.ac-modal-status');
        const resultsEl = modal.querySelector('.ac-modal-results');
        const searchInput = modal.querySelector('.ac-modal-search-input');
        const searchBtn = modal.querySelector('.ac-modal-search-btn');

        function setStatus(msg, isError) {
            if (!msg) {
                statusEl.hidden = true;
                return;
            }
            statusEl.hidden = false;
            statusEl.className = 'ac-modal-status' + (isError ? ' is-error' : '');
            statusEl.textContent = msg;
        }

        function renderCandidates(list) {
            resultsEl.innerHTML = '';
            if (!list || list.length === 0) {
                resultsEl.innerHTML = '<div class="ac-modal-empty">Nessun risultato trovato. Prova a modificare la ricerca qui sopra.</div>';
                return;
            }

            list.forEach(function (cand) {
                const cTmdbId = getField(cand, 'TmdbId', 'tmdbId');
                const cType = getField(cand, 'MediaType', 'mediaType') || 'tv';
                const cTitle = getField(cand, 'Title', 'title') || 'Senza titolo';
                const cYear = getField(cand, 'Year', 'year');
                const cPoster = getField(cand, 'PosterUrl', 'posterUrl');
                const cStatus = getField(cand, 'SeerrStatus', 'seerrStatus');
                const cSource = getField(cand, 'Source', 'source') || '';

                const row = document.createElement('div');
                row.className = 'ac-cand-row';

                row.innerHTML =
                    '<div class="ac-cand-thumb">'
                    + (cPoster ? '<img src="' + escapeHtml(cPoster) + '" alt="' + escapeHtml(cTitle) + '" />' : '<span class="material-icons">movie</span>')
                    + '</div>'
                    + '<div class="ac-cand-meta">'
                    + '<div class="ac-cand-title">' + escapeHtml(cTitle) + (cYear ? ' <span class="ac-cand-year">(' + escapeHtml(cYear) + ')</span>' : '') + '</div>'
                    + '<div class="ac-cand-tags">'
                    + '<span class="ac-tag">' + (cType === 'movie' ? 'Film' : 'Serie TV') + '</span>'
                    + '<span class="ac-tag">TMDB ' + escapeHtml(cTmdbId) + '</span>'
                    + (cSource ? '<span class="ac-tag">' + escapeHtml(cSource.toUpperCase()) + '</span>' : '')
                    + (cStatus && SEERR_STATUS[cStatus] ? '<span class="ac-tag ' + SEERR_STATUS[cStatus].cls + '">' + SEERR_STATUS[cStatus].text + '</span>' : '')
                    + '</div>'
                    + '</div>'
                    + '<div class="ac-cand-action">'
                    + '<button type="button" class="ac-btn ac-btn-primary ac-btn-sm">'
                    + (hasSeerrFinModal ? 'Apri modale' : 'Richiedi')
                    + '</button>'
                    + '</div>';

                const actionBtn = row.querySelector('button');
                actionBtn.addEventListener('click', function () {
                    updateEntryCache(animeId, cTmdbId, cType, cStatus);
                    if (hasSeerrFinModal) {
                        closeModal();
                        openSeerrFinModal(cTmdbId, cType);
                        return;
                    }

                    actionBtn.disabled = true;
                    actionBtn.textContent = 'Invio...';
                    ApiClient.ajax({
                        url: ApiClient.getUrl('AnimeCalendar/request'),
                        type: 'POST',
                        dataType: 'json',
                        contentType: 'application/json',
                        data: JSON.stringify({ tmdbId: cTmdbId, mediaType: cType })
                    }).then(function () {
                        setStatus('Richiesta inviata a Seerr con successo!', false);
                        actionBtn.textContent = 'Inviato';
                        updateEntryCache(animeId, cTmdbId, cType, 2);
                        const pair = getOrCreatePanel();
                        if (pair && isCalendarRoute()) {
                            renderCalendar(pair.panel);
                        }
                    }).catch(function (err) {
                        const msg = (err && err.responseJSON && err.responseJSON.message) || 'Errore durante la richiesta a Seerr.';
                        setStatus(msg, true);
                        actionBtn.disabled = false;
                        actionBtn.textContent = 'Riprova';
                    });
                });

                resultsEl.appendChild(row);
            });
        }

        function runManualSearch() {
            const q = searchInput.value.trim();
            if (!q) {
                return;
            }
            setStatus('', false);
            resultsEl.innerHTML = '<div class="ac-loading ac-loading-sm"><div class="ac-spinner ac-spinner-sm"></div><span>Ricerca in corso...</span></div>';
            fetchJson('AnimeCalendar/search?query=' + encodeURIComponent(q))
                .then(function (hits) {
                    renderCandidates(Array.isArray(hits) ? hits : []);
                })
                .catch(function () {
                    setStatus('Errore durante la ricerca su Seerr/TMDB.', true);
                    resultsEl.innerHTML = '';
                });
        }

        searchBtn.addEventListener('click', runManualSearch);
        searchInput.addEventListener('keydown', function (e) {
            if (e.key === 'Enter') {
                e.preventDefault();
                runManualSearch();
            }
        });

        renderCandidates(candidates);
    }

    function bindEvents() {
        document.addEventListener('click', function (event) {
            if (event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) {
                return;
            }

            const link = event.target.closest && event.target.closest('a[href]');
            if (!link) {
                return;
            }

            if (link.hasAttribute(NAV_ATTR)) {
                event.preventDefault();
                const drawer = link.closest('.MuiDrawer-paper');
                const hiddenDrawer = drawer && getComputedStyle(drawer).visibility === 'hidden';
                if (hiddenDrawer) {
                    event.stopPropagation();
                }
                window.location.hash = ROUTE_HASH;
                syncRouteState();
                return;
            }

            // Leaving Anime Calendar via another header/drawer link.
            const href = link.getAttribute('href') || '';
            if (href.indexOf('#/') === 0 && link.closest('header.MuiAppBar-root, .MuiDrawer-paper')) {
                setTimeout(syncRouteState, 0);
            }
        }, true);

        window.addEventListener('hashchange', function () {
            syncRouteState();
            ensureModernNavLinks();
            ensureLegacyNavLink();
        });

        window.addEventListener('popstate', function () {
            syncRouteState();
        });

        document.addEventListener('viewshow', function () {
            setTimeout(function () {
                ensureModernNavLinks();
                ensureLegacyNavLink();
                syncRouteState();
            }, 80);
        });

        document.addEventListener('seerrfin-request-changed', function () {
            if (isCalendarRoute()) {
                loadCalendar(true);
            }
        });
    }

    function init() {
        if (typeof ApiClient === 'undefined') {
            setTimeout(init, 200);
            return;
        }

        bindEvents();

        loadClientConfig().then(function () {
            ensureModernNavLinks();
            ensureLegacyNavLink();
            syncRouteState();
        });

        let rafPending = false;
        state.observer = new MutationObserver(function () {
            if (rafPending) {
                return;
            }
            rafPending = true;
            requestAnimationFrame(function () {
                rafPending = false;
                ensureModernNavLinks();
                ensureLegacyNavLink();
                if (isCalendarRoute()) {
                    const main = document.querySelector('main') || document.querySelector('.mainAnimatedPages');
                    if (main && !main.classList.contains(ACTIVE_MAIN_CLASS)) {
                        syncRouteState();
                    }
                }
            });
        });

        state.observer.observe(document.body, { childList: true, subtree: true });
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }
})();
