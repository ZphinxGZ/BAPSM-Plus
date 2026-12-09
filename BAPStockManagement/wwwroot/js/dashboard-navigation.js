(() => {
    const carousel = document.getElementById('dashboardSectionCarousel');
    if (!carousel || !window.bootstrap) return;

    const navigation = bootstrap.Carousel.getOrCreateInstance(carousel);
    const tabsBar = carousel.querySelector('.dashboard-section-carousel__tabs');
    const tabs = Array.from(tabsBar.querySelectorAll('[role="tab"]'));
    const previous = carousel.querySelector('[data-bs-slide="prev"]');
    const next = carousel.querySelector('[data-bs-slide="next"]');
    const position = carousel.querySelector('[data-dashboard-position]');
    const header = document.querySelector('.app-header');
    const desktop = matchMedia('(min-width: 1024px)');
    const lastIndex = tabs.length - 1;
    let touchStart = null;

    function placeNavigation() {
        const bounds = carousel.getBoundingClientRect();
        // Reserve 48 px on both sides only when the dashboard can still use at least 764 px.
        const showArrows = desktop.matches && bounds.width >= 860;
        carousel.classList.toggle('has-viewport-arrows', showArrows);
        if (showArrows) {
            carousel.style.setProperty('--dashboard-left', bounds.left + 'px');
            carousel.style.setProperty('--dashboard-right', bounds.right + 'px');
        }
    }

    new ResizeObserver(placeNavigation).observe(carousel);
    desktop.addEventListener('change', placeNavigation);
    placeNavigation();

    carousel.addEventListener('slid.bs.carousel', event => {
        const focused = document.activeElement;
        const selected = tabs[event.to];
        previous.disabled = event.to === 0;
        next.disabled = event.to === lastIndex;
        tabs.forEach(tab => {
            tab.setAttribute('aria-selected', String(tab === selected));
            tab.tabIndex = tab === selected ? 0 : -1;
        });
        position.textContent = selected.textContent + ' · หน้า ' + (event.to + 1) + ' จาก ' + tabs.length;

        if (tabs.includes(focused)) {
            selected.focus({ preventScroll: true });
        } else if (focused === previous && previous.disabled && !next.disabled) {
            next.focus({ preventScroll: true });
        } else if (focused === next && next.disabled && !previous.disabled) {
            previous.focus({ preventScroll: true });
        }

        if (carousel.getBoundingClientRect().top < (header?.getBoundingClientRect().bottom ?? 0)) {
            carousel.scrollIntoView({ block: 'start', behavior: 'instant' });
        }
    });

    for (const tab of tabs) {
        tab.addEventListener('click', () => navigation.to(Number(tab.dataset.dashboardSlide)));
    }

    carousel.addEventListener('keydown', event => {
        if (!event.target.matches('[role="tab"], .dashboard-section-carousel__arrow, .dashboard-section-carousel__indicators button')) return;
        switch (event.key) {
            case 'ArrowLeft': event.preventDefault(); navigation.prev(); break;
            case 'ArrowRight': event.preventDefault(); navigation.next(); break;
            case 'Home': event.preventDefault(); navigation.to(0); break;
            case 'End': event.preventDefault(); navigation.to(lastIndex); break;
        }
    });

    // The tab strip is the only swipe area. Interactive content and browser edge gestures keep their own touch input.
    tabsBar.addEventListener('touchstart', event => {
        touchStart = null;
        if (desktop.matches || event.touches.length !== 1) return;
        const touch = event.touches[0];
        const edge = 24;
        if (touch.clientX < edge || touch.clientX > window.innerWidth - edge) return;
        touchStart = { id: touch.identifier, x: touch.clientX, y: touch.clientY };
    }, { passive: true });

    tabsBar.addEventListener('touchmove', event => {
        if (!touchStart) return;
        const touch = event.touches[0];
        if (event.touches.length !== 1 || touch.identifier !== touchStart.id) {
            touchStart = null;
            return;
        }
        const dx = Math.abs(touch.clientX - touchStart.x);
        const dy = Math.abs(touch.clientY - touchStart.y);
        if (dy > 12 && dy > dx) touchStart = null;
    }, { passive: true });

    tabsBar.addEventListener('touchcancel', () => { touchStart = null; });

    tabsBar.addEventListener('touchend', event => {
        const start = touchStart;
        touchStart = null;
        if (!start || desktop.matches || event.touches.length) return;
        const touch = Array.from(event.changedTouches).find(item => item.identifier === start.id);
        if (!touch) return;
        const dx = touch.clientX - start.x;
        const dy = touch.clientY - start.y;
        if (Math.abs(dx) < 58 || Math.abs(dx) <= Math.abs(dy) * 1.4) return;
        event.preventDefault();
        if (dx < 0) navigation.next();
        else navigation.prev();
    }, { passive: false });
})();
