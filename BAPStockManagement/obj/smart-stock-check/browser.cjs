const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const { chromium } = require('playwright');

(async () => {
    const html = await fs.readFile('obj/smart-stock-check/fixture.html', 'utf8');
    const bootstrapCss = await fs.readFile('wwwroot/lib/bootstrap/dist/css/bootstrap.min.css', 'utf8');
    const css = await fs.readFile('wwwroot/css/site.css', 'utf8');
    const bootstrap = await fs.readFile('wwwroot/lib/bootstrap/dist/js/bootstrap.bundle.min.js', 'utf8');
    const code = await fs.readFile('wwwroot/js/smart-stock-dashboard.js', 'utf8');
    const browser = await chromium.launch({ executablePath: 'C:/Program Files/Google/Chrome/Application/chrome.exe', headless: true });
    try {
        const page = await browser.newPage({ viewport: { width: 1440, height: 1070 }, reducedMotion: 'reduce' });
        const errors = [];
        page.on('pageerror', error => errors.push(error.message));
        const render = async () => {
            await page.setContent('<!doctype html><html lang="th"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><style>' +
                bootstrapCss + css + '</style></head><body><main class="container-fluid px-3 py-3 dashboard-section-carousel"><div class="carousel-inner"><div class="carousel-item active">' +
                html + '</div></div></main><script>' + bootstrap + '</script><script>' + code + '</script></body></html>');
        };
        await render();
        assert.equal(await page.locator('[data-smart-stock-chart] svg circle.smart-stock-live__point--forecast').count(), 1);
        const originalForecast = await page.locator('[data-chart-forecast]').textContent();
        await page.locator('[data-smart-stock-filter="bicycle_20"]').click();
        assert.notEqual(await page.locator('[data-chart-forecast]').textContent(), originalForecast);
        assert.equal(await page.locator('[data-smart-stock-filter="bicycle_20"]').getAttribute('aria-pressed'), 'true');
        await page.screenshot({ path: 'obj/smart-stock-check/dashboard.png', fullPage: true });

        const risk = page.locator('#smartStockriskList');
        const purchase = page.locator('#smartStockpurchaseList');
        const detail = page.locator('#smartStockAnalysisDetail');
        await page.locator('[data-bs-target="#smartStockriskList"]').click();
        await risk.waitFor({ state: 'visible' });
        assert.equal(await risk.locator('[data-list-row]').count(), 10);
        await risk.locator('[data-list-search]').fill('QA-01');
        assert.equal(await risk.locator('[data-list-row]:visible').count(), 1);
        await risk.locator('[data-list-row]:visible button').click();
        await detail.waitFor({ state: 'visible' });
        assert.match(await detail.locator('[data-detail="model"]').textContent(), /SARIMA/);
        assert.match(await detail.locator('[data-detail="identity"]').textContent(), /QA-01/);
        const reason = await detail.locator('[data-detail="reason"]').textContent();
        await page.screenshot({ path: 'obj/smart-stock-check/detail.png' });
        await detail.locator('[data-smart-stock-back]').click();
        await risk.waitFor({ state: 'visible' });
        assert.equal(await risk.locator('[data-list-search]').inputValue(), 'QA-01');
        await risk.locator('.btn-close').click();
        await risk.waitFor({ state: 'hidden' });

        await page.locator('[data-bs-target="#smartStockpurchaseList"]').click();
        await purchase.waitFor({ state: 'visible' });
        await purchase.locator('[data-list-search]').fill('QA-01');
        await purchase.locator('[data-list-row]:visible button').click();
        await detail.waitFor({ state: 'visible' });
        assert.equal(await detail.locator('[data-detail="reason"]').textContent(), reason);
        await page.keyboard.press('Escape');
        await detail.waitFor({ state: 'hidden' });

        await page.setViewportSize({ width: 390, height: 844 });
        await render();
        await page.locator('[data-bs-target="#smartStockriskList"]').click();
        await risk.waitFor({ state: 'visible' });
        await risk.locator('[data-list-row] button').first().click();
        await detail.waitFor({ state: 'visible' });
        assert.equal(await page.evaluate(() => document.documentElement.scrollWidth), 390);
        assert.equal(Math.round((await detail.locator('.modal-dialog').boundingBox()).width), 390);
        await page.screenshot({ path: 'obj/smart-stock-check/mobile-detail.png' });
        assert.deepEqual(errors, []);
        console.log('Browser passed: chart filter, all risks, search, risk and purchase details, back, Escape, and mobile layout.');
    } finally {
        await browser.close();
    }
})().catch(error => { console.error(error); process.exitCode = 1; });

