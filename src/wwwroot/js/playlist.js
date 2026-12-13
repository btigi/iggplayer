export function scrollToCurrent() {
    const el = document.getElementById('playlist-current');
    if (!el) return;

    const header = document.querySelector('.playlist-page > .app-header');
    const player = document.querySelector('.player-bar');
    const topLimit = header ? header.getBoundingClientRect().bottom : 0;
    const bottomLimit = player ? player.getBoundingClientRect().top : window.innerHeight;
    const targetMid = topLimit + Math.max(0, bottomLimit - topLimit) / 2;
    const elMid = el.getBoundingClientRect().top + el.offsetHeight / 2;

    window.scrollBy({ top: elMid - targetMid, behavior: 'smooth' });
}
