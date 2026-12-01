const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const { chromium } = require('playwright');

(async () => {
    const html = await fs.readFile('obj/smart-stock-check/historical.html', 'utf8');
    const css = await fs.readFile('wwwroot/lib/bootstrap/dist/css/bootstrap.min.css', 'utf8') +
        await fs.readFile('wwwroot/css/site.css', 'utf8');
    const bootstrap = await fs.readFile('wwwroot/lib/bootstrap/dist/js/bootstrap.bundle.min.js', 'utf8');
    const code = await fs.readFile('wwwroot/js/smart-stock-dashboard.js', 'utf8');
    const browser = await chromium.launch({ executablePath: 'C:/Program Files/Google/Chrome/Application/chrome.exe', headless: true });
    try {
        const page = await browser.newPage({ viewport: { width: 1370, height: 970 }, reducedMotion: 'reduce' });
        const errors = [];
        page.on('pageerror', error => errors.push(error.message));
        const chart = page.locator('[data-smart-stock-chart]');
        const label = chart.locator('.smart-stock-live__forecast-label');
        const bridge = chart.locator('.smart-stock-live__forecast-bridge');
        const point = chart.locator('.smart-stock-live__point--forecast');
        const detail = page.locator('[data-smart-stock-detail-modal]');
        const list = page.locator('#smartStockriskList');
        async function openView(predicate = () => true) {
            const markup = html.replace(/(<script type="application\/json" data-smart-stock-series>)(.*?)(<\/script>)/s,
                (_, before, json, after) => before + JSON.stringify(JSON.parse(json).filter(predicate)) + after);
            await page.setContent('<!doctype html><html lang="th"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><style>' +
                css + '</style><main class="container-fluid p-3">' + markup + '</main><script>' + bootstrap + '</script><script>' + code + '</script></html>');
        }

        await openView();
        assert.equal(await bridge.count(), 1);
        assert.equal(await point.count(), 1);
        assert.ok(Number(await bridge.getAttribute('x2')) > Number(await bridge.getAttribute('x1')));
        assert.equal(await label.textContent(), 'คาด ' + await page.locator('[data-chart-forecast]').textContent());
        assert.equal(await page.locator('[data-chart-forecast-note]').isVisible(), true);
        const initial = await label.textContent();
        await page.locator('[data-smart-stock-filter="bicycle_16"]').click();
        assert.notEqual(await label.textContent(), initial);
        await page.locator('[data-smart-stock-filter="all"]').click();
        await page.locator('.smart-stock-chart-card').screenshot({ path: 'obj/smart-stock-check/forecast-bridge.png' });

        const analyses = JSON.parse(await page.locator('[data-smart-stock-analyses]').textContent());
        const negative = analyses.find(item => item.purchase.openingStockShortfall > 0 &&
            item.purchase.uncoveredForecastDemand > 0 && item.purchase.safetyStockTopUp > 0);
        const covered = analyses.find(item => item.purchase.suggestedQuantity === 0);
        async function show(item) {
            await page.locator('[data-bs-target="#smartStockriskList"]').click();
            await list.waitFor({ state: 'visible' });
            await list.locator('[data-list-search]').fill(item.sku);
            await list.locator('[data-list-row]:visible button').click();
            await detail.waitFor({ state: 'visible' });
        }
        const format = new Intl.NumberFormat('th-TH');
        await show(negative);
        assert.equal(await detail.locator('[data-detail="stockShortfall"]').textContent(), format.format(negative.purchase.openingStockShortfall) + ' ' + negative.unit);
        assert.equal(await detail.locator('[data-detail="uncoveredDemand"]').textContent(), format.format(negative.purchase.uncoveredForecastDemand) + ' ' + negative.unit);
        assert.equal(await detail.locator('[data-detail="safetyTopUp"]').textContent(), format.format(negative.purchase.safetyStockTopUp) + ' ' + negative.unit);
        assert.equal(await detail.locator('[data-detail="orderTotal"]').textContent(), format.format(negative.purchase.suggestedQuantity) + ' ' + negative.unit);
        assert.equal(await detail.locator('[data-stock-check]').isVisible(), true);
        await page.screenshot({ path: 'obj/smart-stock-check/order-breakdown.png' });
        await page.keyboard.press('Escape');
        await detail.waitFor({ state: 'hidden' });
        await show(covered);
        assert.equal(await detail.locator('[data-order-breakdown]').isVisible(), false);
        await page.keyboard.press('Escape');
        await detail.waitFor({ state: 'hidden' });

        await openView(row => row.forecast === null);
        assert.equal(await bridge.count(), 0);
        assert.equal(await label.count(), 0);
        assert.equal(await page.locator('[data-chart-forecast-note]').isVisible(), false);
        await openView(row => row.forecast !== null);
        assert.equal(await bridge.count(), 0);
        assert.equal(await label.count(), 1);
        assert.match(await page.locator('[data-chart-forecast-note]').textContent(), /กรอบสีส้ม/);

        await page.setViewportSize({ width: 390, height: 844 });
        await openView();
        await page.waitForFunction(() => document.querySelector('[data-smart-stock-chart]').scrollLeft > 0);
        const mobileChart = await chart.boundingBox();
        const mobileLabel = await label.boundingBox();
        assert.ok(mobileLabel.x >= mobileChart.x && mobileLabel.x + mobileLabel.width <= mobileChart.x + mobileChart.width);
        await show(negative);
        assert.equal(await page.evaluate(() => document.documentElement.scrollWidth), 390);
        assert.deepEqual(errors, []);
        console.log('Browser passed: forecast bridge, comparison/filter, single point and missing results, breakdown and mobile.');
    } finally {
        await browser.close();
    }
})().catch(error => { console.error(error); process.exitCode = 1; });
