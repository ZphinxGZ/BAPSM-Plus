const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const { chromium } = require('playwright');

(async () => {
    const current = await fs.readFile('obj/smart-stock-check/fixture.html', 'utf8');
    const historical = await fs.readFile('obj/smart-stock-check/historical.html', 'utf8');
    const css = await fs.readFile('wwwroot/lib/bootstrap/dist/css/bootstrap.min.css', 'utf8') +
        await fs.readFile('wwwroot/css/site.css', 'utf8');
    const code = await fs.readFile('wwwroot/js/smart-stock-dashboard.js', 'utf8');
    const browser = await chromium.launch({ executablePath: 'C:/Program Files/Google/Chrome/Application/chrome.exe', headless: true });
    try {
        const page = await browser.newPage({ viewport: { width: 1400, height: 950 } });
        const errors = [];
        page.on('pageerror', error => errors.push(error.message));
        await page.route('http://smart-stock.test/**', route => {
            const date = new URL(route.request().url()).searchParams.get('forecastDate');
            return route.fulfill({
                contentType: 'text/html; charset=utf-8',
                body: '<!doctype html><html lang="th"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><style>' + css +
                    '</style><main class="container-fluid px-3 py-3">' + (date ? historical : current) +
                    '</main><script>' + code + '</script></html>'
            });
        });
        const open = () => page.goto('http://smart-stock.test/');
        await open();
        const dateInput = page.getByLabel('วันที่ต้องการพยากรณ์');
        assert.equal(await dateInput.inputValue(), '2026-11-26');
        assert.equal(await dateInput.getAttribute('min'), '2026-09-21');
        assert.equal(await dateInput.getAttribute('max'), '2026-11-29');
        await Promise.all([
            page.waitForURL(url => url.searchParams.get('forecastDate') === '2026-11-06' && url.hash === '#smartStockHeading'),
            dateInput.fill('2026-11-06')
        ]);
        assert.equal(await dateInput.inputValue(), '2026-11-06');
        assert.match(await page.locator('#smartStockWeekRange').textContent(), /02\/11.*08\/11\/2026/);
        assert.notEqual(await page.locator('[data-chart-forecast]').textContent(), '—');
        assert.match(await page.locator('[data-smart-stock-detail-modal]').textContent(), /สต็อก ณ 01\/11\/2026/);
        await page.screenshot({ path: 'obj/smart-stock-check/date-desktop.png' });
        await page.setViewportSize({ width: 390, height: 844 });
        await page.reload();
        assert.equal(await page.evaluate(() => document.documentElement.scrollWidth), 390);
        await page.screenshot({ path: 'obj/smart-stock-check/date-mobile.png' });
        assert.deepEqual(errors, []);
        console.log('Browser date picker passed: date change submitted, weekly results updated, desktop and mobile fit.');
    } finally {
        await browser.close();
    }
})().catch(error => { console.error(error); process.exitCode = 1; });
