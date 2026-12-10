(function () {
    var container = document.getElementById('algolia-deals');
    if (!container) return;

    var APP_ID = container.dataset.algoliaAppId;
    var API_KEY = container.dataset.algoliaSearchKey;
    var INDEX = container.dataset.algoliaIndex;

    if (!APP_ID || !API_KEY || !INDEX) return;

    // Dynamic Currency from Navbar Dropdown (.conversion element)
    var convEl = document.querySelector('.conversion');
    var currencyCode = convEl ? (convEl.getAttribute('data-currency') || 'AUD') : 'AUD';
    var currencySymbol = convEl ? (convEl.getAttribute('data-symbol') || '$') : '$';
    var conversionRate = convEl ? (parseFloat(convEl.getAttribute('data-rate')) || 1) : 1;

    var convertPrice = function (audPrice) {
        if (!audPrice || isNaN(audPrice)) return 0;
        if (conversionRate === 1) return Math.round(audPrice);
        return Math.ceil(audPrice * conversionRate);
    };

    // Helper: format unspaced PascalCase names (e.g. CookIslands -> Cook Islands)
    function formatDisplayName(str) {
        if (!str || str === 'all') return str;
        var clean = str.toString().replace(/-[a-z0-9]{8}$/i, '');
        clean = clean.replace(/([a-z0-9])([A-Z])/g, '$1 $2');
        clean = clean.replace(/\s*&\s*/g, ' & ');
        return clean.replace(/\s+/g, ' ').trim();
    }

    var rawClient = algoliasearch(APP_ID, API_KEY);

    // CLIENT INTERCEPTOR: Permanently lock EVERY search request to deals (MoreOptions: 'On Sale')
    // Regardless of currency, active facet, slider, sort, or pagination, non-deal tours can NEVER leak in.
    var searchClient = {
        search: function (requests) {
            var dealRequests = requests.map(function (req) {
                var copyParams = Object.assign({}, req.params);
                var ff = copyParams.facetFilters ? [].concat(copyParams.facetFilters) : [];
                var hasDealFilter = ff.some(function (f) {
                    return (typeof f === 'string' && f.indexOf('On Sale') !== -1) ||
                           (Array.isArray(f) && f.some(function (sf) { return sf.indexOf('On Sale') !== -1; }));
                });
                if (!hasDealFilter) {
                    ff.push('MoreOptions:On Sale');
                }
                copyParams.facetFilters = ff;
                return Object.assign({}, req, { params: copyParams });
            });
            return rawClient.search(dealRequests);
        }
    };

    var searchIndex = INDEX;
    var masterIndex = rawClient.initIndex(INDEX);

    // Initialized without routing so URL query parameters are NEVER written on /travel-deals
    var search = instantsearch({
        indexName: searchIndex,
        searchClient: searchClient,
        searchFunction: function (helper) {
            // Re-enforce MoreOptions: 'On Sale' before every query cycle
            var currentFilters = (helper.state && helper.state.facetFilters) || [];
            var hasSale = currentFilters.some(function (f) {
                return (typeof f === 'string' && f.indexOf('On Sale') !== -1) ||
                       (Array.isArray(f) && f.some(function (sf) { return sf.indexOf('On Sale') !== -1; }));
            });
            if (!hasSale) {
                helper.setQueryParameter('facetFilters', (currentFilters || []).concat(['MoreOptions:On Sale']));
            }
            helper.search();
        }
    });

    var isSyncingDropdowns = false;

    // Helper to safely initialize or get TomSelect instance
    function getOrInitTomSelect(selectEl) {
        if (!selectEl) return null;
        if (selectEl.tomselect) return selectEl.tomselect;
        if (typeof TomSelect !== 'undefined') {
            try {
                return new TomSelect(selectEl, {
                    create: false,
                    searchField: [],
                    controlInput: null,
                    maxOptions: 1000,
                    wrapperClass: 'ts-wrapper search-filter-select-wrapper'
                });
            } catch (e) {
                console.warn('TomSelect init error on ' + selectEl.id, e);
            }
        }
        return null;
    }

    // Helper to dynamically update TomSelect options and active selection
    var updateTomSelect = function (selectId, items, activeVal, defaultText, suffix) {
        var el = document.querySelector(selectId);
        if (!el) return;
        var ts = getOrInitTomSelect(el);

        var newOptions = {};
        newOptions['all'] = { value: 'all', text: defaultText };

        (items || []).forEach(function (item) {
            var rawVal = typeof item === 'object' ? (item.value || item.label) : item;
            var val = rawVal.toString();
            var label = formatDisplayName(typeof item === 'object' ? item.label : item);
            if (suffix && label.indexOf(suffix.trim()) === -1) {
                label += suffix;
            }
            if (typeof item === 'object' && item.count !== undefined) {
                label += ' (' + item.count + ')';
            }
            newOptions[val] = { value: val, text: label };
        });

        if (ts) {
            var curKeys = Object.keys(ts.options).filter(function (k) { return k !== 'all'; }).sort().join('|');
            var newKeys = Object.keys(newOptions).filter(function (k) { return k !== 'all'; }).sort().join('|');
            var targetVal = (activeVal && activeVal !== '') ? activeVal.toString() : 'all';

            if (curKeys !== newKeys || ts.getValue() !== targetVal) {
                isSyncingDropdowns = true;
                ts.clear(true);
                ts.clearOptions();
                Object.keys(newOptions).forEach(function (k) {
                    ts.addOption(newOptions[k]);
                });
                if (targetVal !== 'all' && !ts.options[targetVal]) {
                    ts.addOption({ value: targetVal, text: formatDisplayName(targetVal) });
                }
                ts.setValue(targetVal, true);
                ts.refreshOptions(false);
                isSyncingDropdowns = false;
            }
        } else {
            var optionsHtml = '';
            var curSelected = (activeVal && activeVal !== '') ? activeVal.toString() : 'all';
            Object.keys(newOptions).forEach(function (k) {
                var isSel = (k === curSelected) ? ' selected' : '';
                optionsHtml += '<option value="' + k + '"' + isSel + '>' + newOptions[k].text + '</option>';
            });
            el.innerHTML = optionsHtml;
            el.value = curSelected;
        }
    };

    // Custom Menu Connector for Destination, Experience, Duration dropdowns
    var customMenuDropdown = instantsearch.connectors.connectMenu(
        function (renderOptions, isFirstRender) {
            var items = renderOptions.items;
            var refine = renderOptions.refine;
            var widgetParams = renderOptions.widgetParams;
            var helper = renderOptions.helper;

            var selectEl = document.querySelector(widgetParams.container);
            if (!selectEl) return;

            var ts = getOrInitTomSelect(selectEl);

            var activeValue = null;
            var refinedItem = items.find(function (i) { return i.isRefined; });
            if (refinedItem) {
                activeValue = refinedItem.value;
            } else if (helper && typeof helper.getHierarchicalFacetBreadcrumb === 'function') {
                var breadcrumb = helper.getHierarchicalFacetBreadcrumb(widgetParams.attribute);
                if (breadcrumb && breadcrumb.length > 0) {
                    activeValue = breadcrumb[0];
                }
            }

            if (!activeValue) {
                var uiState = (renderOptions.instantSearchInstance || search).getUiState();
                var indexKey = search.indexName || searchIndex;
                var indexState = (uiState && uiState[indexKey]) || {};
                if (indexState.menu && indexState.menu[widgetParams.attribute]) {
                    activeValue = indexState.menu[widgetParams.attribute];
                }
            }

            if (isFirstRender) {
                var handleSelection = function (val) {
                    if (isSyncingDropdowns) return;
                    if (val === 'all' || !val) {
                        var current = (helper && helper.getHierarchicalFacetBreadcrumb && helper.getHierarchicalFacetBreadcrumb(widgetParams.attribute)[0]) || activeValue;
                        if (current) {
                            refine(current);
                        } else {
                            refine('');
                        }
                    } else {
                        refine(val);
                    }
                };

                if (ts) {
                    ts.on('change', handleSelection);
                } else {
                    selectEl.addEventListener('change', function (e) {
                        handleSelection(e.target.value);
                    });
                }
            }

            // Sync dropdown options whenever Algolia updates
            updateTomSelect(widgetParams.container, items, activeValue, widgetParams.defaultOption || 'See All', widgetParams.suffix);
        }
    );

    // Custom Range Slider for Price Range with dynamic labels (.from-value and .to-value)
    var customPriceRangeSlider = instantsearch.connectors.connectRange(
        function (renderOptions, isFirstRender) {
            var range = renderOptions.range;
            var start = renderOptions.start;
            var refine = renderOptions.refine;
            var widgetParams = renderOptions.widgetParams;

            var containerEl = document.querySelector(widgetParams.container);
            if (!containerEl) return;

            var min = (range && typeof range.min === 'number' && isFinite(range.min)) ? range.min : 0;
            var max = (range && typeof range.max === 'number' && isFinite(range.max)) ? range.max : 20000;

            if (min >= max) {
                max = min + 1;
            }

            var currentMin = (start && start[0] !== -Infinity && start[0] !== undefined && isFinite(start[0])) ? start[0] : min;
            var currentMax = (start && start[1] !== Infinity && start[1] !== undefined && isFinite(start[1])) ? start[1] : max;

            currentMin = Math.max(min, Math.min(currentMin, max));
            currentMax = Math.min(max, Math.max(currentMax, min));

            // Update dynamic price labels
            var fromLabel = document.querySelector('.from-value');
            var toLabel = document.querySelector('.to-value');
            if (fromLabel) fromLabel.textContent = currencySymbol + convertPrice(currentMin).toLocaleString();
            if (toLabel) toLabel.textContent = currencySymbol + convertPrice(currentMax).toLocaleString();

            var minInput = containerEl.querySelector('.range-min');
            var maxInput = containerEl.querySelector('.range-max');
            var fill = containerEl.querySelector('.slider-fill');

            if (!minInput) {
                containerEl.innerHTML =
                    '<div class="dual-slider-wrap">' +
                    '<div class="range-slider-container">' +
                    '<div class="slider-track"></div>' +
                    '<div class="slider-fill"></div>' +
                    '<input type="range" class="range-min">' +
                    '<input type="range" class="range-max">' +
                    '</div>' +
                    '</div>';

                minInput = containerEl.querySelector('.range-min');
                maxInput = containerEl.querySelector('.range-max');
                fill = containerEl.querySelector('.slider-fill');

                function updateTrack() {
                    var cMin = parseInt(minInput.value, 10);
                    var cMax = parseInt(maxInput.value, 10);
                    var rMin = parseInt(minInput.min, 10);
                    var rMax = parseInt(minInput.max, 10);
                    var span = (rMax - rMin) || 1;

                    var p1 = Math.max(0, Math.min(100, ((cMin - rMin) / span) * 100));
                    var p2 = Math.max(0, Math.min(100, ((cMax - rMin) / span) * 100));

                    fill.style.left = p1 + '%';
                    fill.style.width = (p2 - p1) + '%';

                    if (fromLabel) fromLabel.textContent = currencySymbol + convertPrice(cMin).toLocaleString();
                    if (toLabel) toLabel.textContent = currencySymbol + convertPrice(cMax).toLocaleString();
                }

                minInput.addEventListener('input', function () {
                    if (parseInt(minInput.value, 10) > parseInt(maxInput.value, 10)) {
                        minInput.value = maxInput.value;
                    }
                    updateTrack();
                });

                maxInput.addEventListener('input', function () {
                    if (parseInt(maxInput.value, 10) < parseInt(minInput.value, 10)) {
                        maxInput.value = minInput.value;
                    }
                    updateTrack();
                });

                minInput.addEventListener('change', function () {
                    refine([parseInt(minInput.value, 10), parseInt(maxInput.value, 10)]);
                });

                maxInput.addEventListener('change', function () {
                    refine([parseInt(minInput.value, 10), parseInt(maxInput.value, 10)]);
                });
            }

            minInput.min = min;
            minInput.max = max;
            maxInput.min = min;
            maxInput.max = max;

            minInput.value = currentMin;
            maxInput.value = currentMax;

            var rSpan = (max - min) || 1;
            var perc1 = Math.max(0, Math.min(100, ((currentMin - min) / rSpan) * 100));
            var perc2 = Math.max(0, Math.min(100, ((currentMax - min) / rSpan) * 100));

            fill.style.left = perc1 + '%';
            fill.style.width = (perc2 - perc1) + '%';
        }
    );

    function syncSortViewSelectWidget(containerSelector, items, currentValue, ariaLabel, modifierClass, onSelect) {
        var container = document.querySelector(containerSelector);
        if (!container) return;

        var selectEl = container.querySelector('select');
        if (!selectEl) {
            selectEl = document.createElement('select');
            selectEl.className = 'form-select shadow-sm';
            selectEl.setAttribute('aria-label', ariaLabel);
            items.forEach(function (opt) {
                var optionEl = document.createElement('option');
                optionEl.value = String(opt.value);
                optionEl.textContent = opt.label;
                if (String(opt.value) === String(currentValue)) optionEl.selected = true;
                selectEl.appendChild(optionEl);
            });
            container.innerHTML = '';
            container.appendChild(selectEl);
        }

        if (window.TomSelect && !selectEl.tomselect) {
            var ts = new TomSelect(selectEl, {
                create: false,
                controlInput: null,
                searchField: [],
                maxOptions: 50,
                wrapperClass: 'ts-wrapper sort-view-ts-wrapper ' + modifierClass
            });
            ts.on('change', function (val) {
                if (selectEl._isSyncing) return;
                onSelect(val);
            });
        } else if (!selectEl._changeBound) {
            selectEl._changeBound = true;
            selectEl.addEventListener('change', function () {
                onSelect(this.value);
            });
        }

        var strVal = String(currentValue);
        if (selectEl.tomselect) {
            if (selectEl.tomselect.getValue() !== strVal) {
                selectEl._isSyncing = true;
                selectEl.tomselect.setValue(strVal, true);
                selectEl._isSyncing = false;
            }
        } else {
            selectEl.value = strVal;
        }
    }

    search.addWidgets([
        // Configure widget: permanent deals filter
        instantsearch.widgets.configure({
            hitsPerPage: 30,
            facetFilters: ['MoreOptions:On Sale']
        }),

        // 1. Destination Dropdown (#searchbox-destination)
        customMenuDropdown({
            container: '#searchbox-destination',
            attribute: 'Destinations',
            defaultOption: 'See All',
            limit: 100,
            sortBy: ['name:asc']
        }),

        // 2. Experience Dropdown (#searchbox-experience)
        customMenuDropdown({
            container: '#searchbox-experience',
            attribute: 'Experiences',
            defaultOption: 'See All',
            limit: 100,
            sortBy: ['name:asc']
        }),

        // 3. Duration Dropdown (#searchbox-duration)
        customMenuDropdown({
            container: '#searchbox-duration',
            attribute: 'Duration',
            defaultOption: 'See All',
            suffix: ' Days',
            limit: 100,
            sortBy: ['name:asc']
        }),

        // 4. Price Range Slider (#range-slider-price) - Restricted strictly to Deals
        customPriceRangeSlider({
            container: '#range-slider-price',
            attribute: 'Price'
        }),

        // 5. Deals Stats (#deal_stats) - Formats strictly as "7 Deals Found" on one clean line
        instantsearch.widgets.stats({
            container: '#deal_stats',
            templates: {
                text: function (data) {
                    return '<span class="deals-count-num fw-bold">' + data.nbHits.toLocaleString() + '</span> Deals Found';
                }
            }
        }),

        // 6. Sort By (#sort-by) & 7. Hits Per Page (#hits-per-page)
        instantsearch.connectors.connectSortBy(function (renderOptions) {
            syncSortViewSelectWidget(
                renderOptions.widgetParams.container,
                renderOptions.options || [],
                renderOptions.currentRefinement,
                'Sort results',
                'sort-view-ts-wrapper--sort',
                function (val) { renderOptions.refine(val); }
            );
        })({
            container: '#sort-by',
            items: [
                { label: 'Price: Low to High', value: INDEX },
                { label: 'Price: High to Low', value: INDEX + '_price_desc' },
                { label: 'Newest to Oldest', value: INDEX + '_date_desc' },
                { label: 'Oldest to Newest', value: INDEX + '_date_asc' },
                { label: 'Alphabetical: A to Z', value: INDEX + '_alpha_asc' },
                { label: 'Alphabetical: Z to A', value: INDEX + '_alpha_desc' },
                { label: 'Duration: Short to Long', value: INDEX + '_duration_asc' },
                { label: 'Duration: Long to Short', value: INDEX + '_duration_desc' }
            ]
        }),

        instantsearch.connectors.connectHitsPerPage(function (renderOptions) {
            var items = renderOptions.items || [];
            var refinedItem = items.find(function (i) { return i.isRefined; }) || items[0];
            var currentVal = refinedItem ? String(refinedItem.value) : '30';
            syncSortViewSelectWidget(
                renderOptions.widgetParams.container,
                items,
                currentVal,
                'Results per page',
                'sort-view-ts-wrapper--view',
                function (val) { renderOptions.refine(parseInt(val, 10)); }
            );
        })({
            container: '#hits-per-page',
            items: [
                { label: '30', value: 30, default: true },
                { label: '60', value: 60 }
            ]
        }),

        // 8. Deals Hits Grid (#deal_hits) - Clean Card UI WITHOUT "View offer" button
        instantsearch.widgets.hits({
            container: '#deal_hits',
            cssClasses: {
                list: 'row g-4 list-unstyled m-0 p-0',
                item: 'col-12 col-md-6 col-lg-4'
            },
            templates: {
                item: function (hit) {
                    var saveAmount = (hit.OriginalPrice && hit.OriginalPrice > hit.Price) ? (hit.OriginalPrice - hit.Price) : (hit.DiscountAmount || 0);
                    var dest = (hit.Destinations && hit.Destinations.length > 0) ? formatDisplayName(hit.Destinations[0]).toUpperCase() : 'EXCLUSIVE';

                    var dealTitle = '';
                    if (hit.DiscountText && hit.DiscountText.trim()) {
                        dealTitle = hit.DiscountText.trim();
                    } else if (saveAmount > 0) {
                        dealTitle = dest + ' ON SALE - SAVE ' + currencySymbol + convertPrice(saveAmount).toLocaleString();
                    } else {
                        dealTitle = dest + ' ON SALE';
                    }

                    var dealDesc = hit.TourName || hit.Title || '';
                    var imgUrl = hit.ImageUrl || hit.TourHeroImage || '';
                    var alt = hit.ImageAlt || hit.TourHeroImageAltTag || dealDesc;
                    var url = hit.Url || '#';

                    // Entire card is clickable link without "View offer" button
                    return '<div class="item" data-mh="even-item">' +
                        '<a href="' + url + '" class="inner" data-mh="even-inner">' +
                        '<img loading="lazy" src="' + imgUrl + '" alt="' + alt + '">' +
                        '<div class="tint"></div>' +
                        '<div class="title" data-mh="even-title">' + dealTitle + '</div>' +
                        '<div class="description" data-mh="even-description">' + dealDesc + '</div>' +
                        '</a>' +
                        '</div>';
                },
                empty: '<div class="col-12 text-center py-5 text-muted fs-5">No deals found matching your criteria.</div>'
            }
        }),

        // 9. Bottom Search Pagination (#pagination)
        instantsearch.widgets.pagination({
            container: '#pagination',
            padding: (function () {
                if (typeof window === 'undefined') return 3;
                var isMobileDevice = /Android|webOS|iPhone|iPad|iPod|BlackBerry|IEMobile|Opera Mini/i.test(navigator.userAgent);
                var w = Math.min(window.innerWidth || 9999, (window.screen && window.screen.width) || 9999);
                return (isMobileDevice || w < 992) ? 1 : 3;
            })(),
            cssClasses: {
                list: 'pagination custom-pagination justify-content-center m-0',
                item: 'page-item',
                link: 'page-link',
                selectedItem: 'active',
                disabledItem: 'disabled'
            }
        })
    ]);

    search.on('render', function () {
        var results = search.helper.lastResults;
        var pagContainer = document.getElementById('pagination');
        var navContainer = document.getElementById('pagination-nav');

        if (results && results.nbHits <= results.hitsPerPage) {
            if (navContainer) navContainer.classList.add('d-none');
            if (pagContainer) pagContainer.classList.add('d-none');
        } else {
            if (navContainer) navContainer.classList.remove('d-none');
            if (pagContainer) pagContainer.classList.remove('d-none');
        }
    });

    search.start();

    // Preload deal facet options strictly filtered by MoreOptions: 'On Sale'
    masterIndex.search('', {
        facetFilters: ['MoreOptions:On Sale'],
        facets: ['Destinations', 'Experiences', 'Duration'],
        hitsPerPage: 0
    }).then(function (res) {
        if (!res || !res.facets) return;

        var destFacets = res.facets['Destinations'] || {};
        var expFacets = res.facets['Experiences'] || {};
        var durFacets = res.facets['Duration'] || {};

        var destItems = Object.keys(destFacets).sort().map(function (k) {
            return { value: k, label: k, count: destFacets[k] };
        });
        var expItems = Object.keys(expFacets).sort().map(function (k) {
            return { value: k, label: k, count: expFacets[k] };
        });
        var durItems = Object.keys(durFacets).sort(function (a, b) {
            return parseInt(a, 10) - parseInt(b, 10);
        }).map(function (k) {
            return { value: k, label: k, count: durFacets[k] };
        });

        var uiState = (search.getUiState() && search.getUiState()[searchIndex]) || {};
        var activeDest = (uiState.menu && uiState.menu.Destinations) || null;
        var activeExp = (uiState.menu && uiState.menu.Experiences) || null;
        var activeDur = (uiState.menu && uiState.menu.Duration) || null;

        updateTomSelect('#searchbox-destination', destItems, activeDest, 'See All');
        updateTomSelect('#searchbox-experience', expItems, activeExp, 'See All');
        updateTomSelect('#searchbox-duration', durItems, activeDur, 'See All', ' Days');
    }).catch(function (err) {
        console.warn('Master deals facet preload error:', err);
    });
})();
