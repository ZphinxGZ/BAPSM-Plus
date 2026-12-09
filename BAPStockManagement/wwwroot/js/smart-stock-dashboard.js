function initializeSmartStockDashboard(dashboard) {
    const number = new Intl.NumberFormat('th-TH', { maximumFractionDigits: 0 });
    const shortDate = new Intl.DateTimeFormat('th-TH-u-ca-gregory', { day: 'numeric', month: 'short', timeZone: 'UTC' });
    const fullDate = new Intl.DateTimeFormat('th-TH-u-ca-gregory', { day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' });
    const toDate = value => new Date(value + 'T00:00:00Z');
    const addDays = (value, days) => new Date(value.getTime() + days * 86400000);
    const weekRange = week => fullDate.format(week) + ' – ' + fullDate.format(addDays(week, 6));

    const targetWeek = toDate(dashboard.dataset.forecastWeek);
    const series = JSON.parse(dashboard.querySelector('[data-smart-stock-series]').textContent);
    const segments = JSON.parse(dashboard.querySelector('[data-smart-stock-segments]').textContent);
    const analyses = new Map(JSON.parse(dashboard.querySelector('[data-smart-stock-analyses]').textContent)
        .map(item => [String(item.risk.productId), item]));
    const chart = dashboard.querySelector('[data-smart-stock-chart]');
    const svg = chart.querySelector('svg');
    const pointDetail = dashboard.querySelector('[data-chart-point-detail]');
    const comparison = dashboard.querySelector('[data-chart-comparison]');
    const filters = Array.from(dashboard.querySelectorAll('[data-smart-stock-filter]'));

    function svgElement(tag, attributes, value) {
        const element = document.createElementNS('http://www.w3.org/2000/svg', tag);
        Object.entries(attributes).forEach(([name, attributeValue]) => element.setAttribute(name, attributeValue));
        if (value != null) element.textContent = value;
        return element;
    }

    function sumKnown(items, select) {
        const values = items.map(select).filter(value => value != null);
        return values.length ? values.reduce((sum, value) => sum + value, 0) : null;
    }

    function renderChart(selection) {
        const selected = segments.find(segment => segment.segment === selection);
        const activeSegments = selected ? [selected] : segments;
        const forecast = sumKnown(activeSegments, segment => segment.forecast);
        const actuals = new Map();
        for (const row of series) {
            if (row.actual == null || (selected && row.segment !== selection)) continue;
            actuals.set(row.weekStart, (actuals.get(row.weekStart) ?? 0) + row.actual);
        }
        const points = Array.from(actuals).sort(([a], [b]) => a.localeCompare(b));
        const actualTotal = sumKnown(points, ([, quantity]) => quantity);
        const inputDates = activeSegments.map(segment => segment.inputThrough).filter(Boolean).sort();
        const scopedAnalyses = Array.from(analyses.values()).filter(item => !selected || item.segmentLabel === selected.label);
        const riskCount = scopedAnalyses.filter(item => ['High', 'Medium'].includes(item.risk.riskLevel)).length;
        dashboard.querySelector('[data-chart-actual]').textContent = actualTotal == null ? '—' : number.format(actualTotal) + ' หน่วย';
        dashboard.querySelector('[data-chart-forecast]').textContent = forecast == null ? '—' : number.format(forecast) + ' หน่วย';
        dashboard.querySelector('[data-forecast-risk]').textContent = scopedAnalyses.length ? number.format(riskCount) + ' รายการ' : '—';
        dashboard.querySelector('[data-forecast-input-through]').textContent = inputDates.length
            ? fullDate.format(toDate(inputDates.at(-1))) : '—';

        const group = selected ? 'กลุ่ม' + selected.label : '';
        dashboard.querySelector('[data-forecast-summary]').textContent = forecast == null
            ? 'ยังไม่มีผลพยากรณ์' + group + 'สำหรับช่วง ' + weekRange(targetWeek)
            : 'จากยอดขายก่อนวันที่ ' + fullDate.format(targetWeek) + ' โมเดลคาดว่า' + group + 'จะขายได้ ' +
                number.format(forecast) + ' หน่วย ในช่วง ' + weekRange(targetWeek);

        const matched = activeSegments.filter(segment => segment.targetWeekActual != null && segment.forecast != null);
        const recordedActual = sumKnown(matched, segment => segment.targetWeekActual);
        const matchedForecast = sumKnown(matched, segment => segment.forecast);
        const fullComparison = matched.length > 0 && matched.length === activeSegments.filter(segment => segment.forecast != null).length;
        comparison.hidden = recordedActual == null;
        if (recordedActual != null) {
            comparison.textContent = 'เปรียบเทียบสัปดาห์ที่พยากรณ์ (' + number.format(matched.length) +
                ' กลุ่มที่มียอดจริงบันทึก) · ยอดขายจริง ' + number.format(recordedActual) +
                ' หน่วย · ยอดขายพยากรณ์ ' + number.format(matchedForecast) + ' หน่วย';
        }
        const comparableActual = fullComparison ? recordedActual : null;
        svg.replaceChildren();
        pointDetail.hidden = true;
        const empty = forecast == null && points.length === 0;
        svg.toggleAttribute('hidden', empty);
        chart.querySelector('[data-chart-empty]').hidden = !empty;
        if (empty) return;

        const left = 62;
        const divider = 652;
        const right = 891;
        const plotTop = 50;
        const plotBottom = 242;
        const targetX = comparableActual == null ? 772 : 744;
        const actualX = 812;
        const ceiling = Math.max(1, Math.ceil(Math.max(forecast ?? 0, comparableActual ?? 0,
            ...points.map(([, quantity]) => quantity)) / 5)) * 5;
        const x = index => points.length <= 1 ? divider - 27 : left + index * (divider - left - 27) / (points.length - 1);
        const y = quantity => plotBottom - quantity * (plotBottom - plotTop) / ceiling;
        svg.append(
            svgElement('rect', { x: divider, y: 8, width: right - divider, height: 292, rx: 8, class: 'smart-stock-live__forecast-week' }),
            svgElement('text', { x: left, y: 30, class: 'smart-stock-live__chart-heading' }, 'ยอดขายจริงในอดีต'),
            svgElement('text', { x: 772, y: 30, 'text-anchor': 'middle', class: 'smart-stock-live__chart-heading smart-stock-live__forecast-date' }, 'ช่วงเวลาพยากรณ์')
        );
        for (let index = 0; index <= 5; index++) {
            const tick = index * ceiling / 5;
            svg.append(svgElement('line', { x1: left, x2: right, y1: y(tick), y2: y(tick), class: 'smart-stock-live__grid' }),
                svgElement('text', { x: left - 8, y: y(tick) + 4, 'text-anchor': 'end' }, number.format(tick)));
        }
        svg.append(svgElement('line', { x1: divider, x2: divider, y1: 45, y2: 253, class: 'smart-stock-live__divider' }));

        const actualLine = points.map(([, quantity], index) => x(index) + ',' + y(quantity));
        if (actualLine.length) {
            svg.append(svgElement('polyline', { points: actualLine.join(' '), class: 'smart-stock-actual-line', fill: 'none' }));
        }
        if (forecast != null && points.length) {
            const last = points.length - 1;
            svg.append(svgElement('line', { x1: x(last), y1: y(points[last][1]), x2: targetX, y2: y(forecast),
                class: 'smart-stock-live__forecast-bridge' }));
        }

        function addPoint(pointX, quantity, week, type, caption) {
            const label = caption + ' · ' + weekRange(week) + ' · ' + number.format(quantity) + ' หน่วย';
            const pointY = y(quantity);
            const mark = svgElement('g', { tabindex: '0', role: 'img', 'aria-label': label, class: 'smart-stock-live__marker' });
            mark.append(svgElement('title', {}, label),
                type === 'comparison'
                    ? svgElement('rect', { x: pointX - 5, y: pointY - 5, width: 10, height: 10, class: 'smart-stock-live__point--actual' })
                    : svgElement('circle', { cx: pointX, cy: pointY, r: type === 'forecast' ? 6 : 4,
                        class: 'smart-stock-live__point--' + type }));
            const show = () => {
                pointDetail.textContent = label;
                pointDetail.hidden = false;
            };
            for (const event of ['focus', 'pointerenter', 'click']) mark.addEventListener(event, show);
            svg.append(mark);
        }

        const labelStep = Math.max(1, Math.ceil(points.length / 7));
        points.forEach(([isoWeek, quantity], index) => {
            const week = toDate(isoWeek);
            if (index % labelStep === 0 || index === points.length - 1) {
                svg.append(svgElement('text', { x: x(index), y: 266, 'text-anchor': 'middle' }, shortDate.format(week)));
            }
            addPoint(x(index), quantity, week, 'actual', 'ยอดขายจริง');
        });
        if (forecast != null) {
            addPoint(targetX, forecast, targetWeek, 'forecast', 'ยอดขายพยากรณ์');
            svg.append(svgElement('text', { x: targetX, y: y(forecast) - 12, 'text-anchor': 'middle',
                class: 'smart-stock-live__forecast-date' }, 'คาด ' + number.format(forecast)));
        } else {
            svg.append(svgElement('text', { x: 772, y: 140, 'text-anchor': 'middle' }, 'ยังไม่มีผลพยากรณ์'));
        }
        if (comparableActual != null) {
            addPoint(actualX, comparableActual, targetWeek, 'comparison', 'ยอดขายจริงของสัปดาห์ที่พยากรณ์');
            svg.append(svgElement('text', { x: actualX, y: y(comparableActual) - 12, 'text-anchor': 'middle',
                class: 'smart-stock-live__chart-heading' }, 'จริง ' + number.format(comparableActual)));
        }
        svg.append(svgElement('text', { x: 772, y: 270, 'text-anchor': 'middle', class: 'smart-stock-live__forecast-date' },
            fullDate.format(targetWeek) + ' –'),
            svgElement('text', { x: 772, y: 288, 'text-anchor': 'middle', class: 'smart-stock-live__forecast-date' },
                fullDate.format(addDays(targetWeek, 6))));
    }

    for (const filter of filters) {
        filter.addEventListener('click', () => {
            for (const item of filters) {
                const selected = item === filter;
                item.classList.toggle('btn-primary', selected);
                item.classList.toggle('btn-outline-secondary', !selected);
                item.setAttribute('aria-pressed', String(selected));
            }
            renderChart(filter.dataset.smartStockFilter);
        });
    }
    renderChart('all');

    const listOpeners = new WeakMap();
    for (const list of dashboard.querySelectorAll('[data-smart-stock-list]')) {
        list.addEventListener('show.bs.modal', event => {
            if (event.relatedTarget) listOpeners.set(list, event.relatedTarget);
        });

        const search = list.querySelector('[data-list-search]');
        if (!search) continue;

        const filter = list.querySelector('[data-list-risk]');
        const count = list.querySelector('[data-list-count]');
        const noMatches = list.querySelector('[data-list-no-matches]');
        const rows = Array.from(list.querySelectorAll('[data-list-row]'));
        function filterRows() {
            const term = search.value.trim().toLocaleLowerCase();
            let shown = 0;
            for (const row of rows) {
                const matches = row.dataset.query.toLocaleLowerCase().includes(term) &&
                    (!filter.value || filter.value === row.dataset.risk);
                row.hidden = !matches;
                if (matches) shown++;
            }
            count.textContent = number.format(shown) + ' รายการ';
            noMatches.hidden = shown > 0;
        }
        search.addEventListener('input', filterRows);
        filter.addEventListener('change', filterRows);
    }

    const detail = dashboard.querySelector('[data-smart-stock-detail-modal]');
    const back = detail.querySelector('[data-smart-stock-back]');
    const fields = new Map(Array.from(detail.querySelectorAll('[data-detail]'))
        .map(field => [field.dataset.detail, field]));
    const breakdown = detail.querySelector('[data-order-breakdown]');
    const stockCheck = detail.querySelector('[data-stock-check]');
    const levels = { High: 'สูง', Medium: 'ปานกลาง', Low: 'ต่ำ' };
    let origin = null;
    let restoreList = false;

    function populate(item) {
        const { risk, purchase } = item;
        const quantity = value => number.format(value) + ' ' + item.unit;
        const values = {
            identity: item.sku + ' · ' + item.segmentLabel,
            name: risk.productName,
            risk: 'ความเสี่ยง' + levels[risk.riskLevel],
            action: purchase.suggestedQuantity > 0 ? 'แนะนำสั่งเพิ่ม ' + quantity(purchase.suggestedQuantity) : 'ยังไม่ต้องสั่งเพิ่ม',
            reason: purchase.recommendationReason,
            stock: quantity(risk.currentStock),
            demand: quantity(risk.forecastDemand),
            safety: quantity(risk.safetyStock),
            remaining: quantity(risk.estimatedRemainingStock),
            orderTotal: quantity(purchase.suggestedQuantity),
            model: item.model,
            share: new Intl.NumberFormat('th-TH', { style: 'percent', maximumFractionDigits: 1 }).format(item.salesShare)
        };
        Object.entries(values).forEach(([key, value]) => { fields.get(key).textContent = value; });
        const portions = {
            stockShortfall: purchase.openingStockShortfall,
            uncoveredDemand: purchase.uncoveredForecastDemand,
            safetyTopUp: purchase.safetyStockTopUp
        };
        Object.entries(portions).forEach(([key, value]) => {
            const field = fields.get(key);
            field.textContent = quantity(value);
            field.parentElement.hidden = value === 0;
        });
        breakdown.hidden = purchase.suggestedQuantity <= 0;
        stockCheck.hidden = purchase.openingStockShortfall <= 0;
        fields.get('risk').className = 'smart-stock-risk smart-stock-risk-' + risk.riskLevel.toLowerCase();
    }

    dashboard.addEventListener('click', event => {
        const trigger = event.target.closest('[data-smart-stock-detail]');
        if (!trigger || !window.bootstrap || detail.classList.contains('show')) return;
        const item = analyses.get(trigger.dataset.smartStockDetail);
        if (!item) return;
        const list = trigger.closest('[data-smart-stock-list]');
        origin = { trigger, list };
        restoreList = false;
        back.hidden = !list;
        populate(item);
        const showDetail = () => bootstrap.Modal.getOrCreateInstance(detail).show(trigger);
        if (list) {
            list.addEventListener('hidden.bs.modal', showDetail, { once: true });
            bootstrap.Modal.getOrCreateInstance(list).hide();
        } else {
            showDetail();
        }
    });

    back.addEventListener('click', () => {
        if (!origin?.list) return;
        restoreList = true;
        bootstrap.Modal.getOrCreateInstance(detail).hide();
    });

    detail.addEventListener('hidden.bs.modal', () => {
        if (!origin) return;
        const { list, trigger } = origin;
        if (restoreList) {
            list.addEventListener('shown.bs.modal', () => trigger.focus(), { once: true });
            bootstrap.Modal.getOrCreateInstance(list).show(listOpeners.get(list));
        } else {
            (list ? listOpeners.get(list) : trigger)?.focus();
        }
        origin = null;
    });
}

const renderedDashboard = document.querySelector('[data-smart-stock-dashboard]');
if (renderedDashboard) {
    initializeSmartStockDashboard(renderedDashboard);
}

const forecastSlide = document.querySelector('[data-smart-stock-url]');
if (forecastSlide) {
    const status = forecastSlide.querySelector('[data-smart-stock-status]');
    const retry = forecastSlide.querySelector('[data-smart-stock-retry]');
    let loading = false;

    async function loadForecast() {
        if (loading) return;
        loading = true;
        retry.hidden = true;
        status.textContent = 'กำลังโหลดผลพยากรณ์…';

        try {
            const response = await fetch(forecastSlide.dataset.smartStockUrl);
            if (response.redirected) {
                window.location.reload();
                return;
            }
            if (!response.ok) throw new Error('Smart Stock request failed');

            const template = document.createElement('template');
            template.innerHTML = await response.text();
            const dashboard = template.content.querySelector('[data-smart-stock-dashboard]');
            if (!dashboard) throw new Error('Smart Stock response is missing');

            forecastSlide.append(dashboard);
            try {
                initializeSmartStockDashboard(dashboard);
            } catch (error) {
                dashboard.remove();
                throw error;
            }
            status.parentElement.remove();
            observer.disconnect();
        } catch {
            status.textContent = 'โหลดผลพยากรณ์ไม่สำเร็จ';
            retry.hidden = false;
        } finally {
            loading = false;
        }
    }

    const loadWhenActive = () => {
        if (retry.hidden && forecastSlide.classList.contains('active')) {
            void loadForecast();
        }
    };
    const observer = new MutationObserver(loadWhenActive);
    observer.observe(forecastSlide, { attributes: true, attributeFilter: ['class'] });
    retry.addEventListener('click', loadForecast);
    loadWhenActive();
}
