/* The designs of this computer: what answers the page is on this computer too. So it is never offline, also without any network: it saves, prints and exports. */
Object.defineProperty(navigator, 'onLine', { get: function () { return true; }, configurable: true });
window.addEventListener('offline', function (ev) { ev.stopImmediatePropagation(); });
