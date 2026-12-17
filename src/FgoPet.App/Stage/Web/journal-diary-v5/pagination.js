
'use strict';

// Page geometry stays in unscaled design pixels. Only the visible spread is mounted.
window.DiaryPaginator = class {
  constructor(box, footer, render) {
    const plane = document.createElement('div');
    plane.id = 'measure';
    plane.className = 'page-plane page-left';
    plane.inert = true;
    plane.style.width = box.w + 'px';
    plane.style.height = box.h + 'px';
    plane.innerHTML = '<div class="page-body flow"></div>' + footer;
    document.body.append(plane);
    this.body = plane.firstElementChild;
    this.render = render;
    this.segmenter = new Intl.Segmenter('zh', {granularity:'grapheme'});
    this.keys = [];
    this.pages = [];
  }

  async layout(entries, force) {
    const keys = entries.map(e => JSON.stringify(e));
    let first = 0;
    while (!force && first < keys.length && keys[first] === this.keys[first]) first++;
    // Preserve completed pages before the changed entry. Refill the last partial page.
    const pages = [];
    for (const page of this.pages) {
      const prefix = page.filter(part => part.index < first);
      if (prefix.length) pages.push(prefix);
      if (prefix.length !== page.length) break;
    }
    if (!pages.length) pages.push([]);
    const body = this.body;
    body.innerHTML = pages.at(-1).map(this.render).join('');
    const next = () => { pages.push([]); body.replaceChildren(); };
    const fits = node => node.getBoundingClientRect().bottom <= body.getBoundingClientRect().bottom + 0.01;
    let start = performance.now();
    const yieldFrame = async () => {
      if (performance.now() - start > 12) {
        await new Promise(requestAnimationFrame);
        start = performance.now();
      }
    };
    for (let index = first; index < entries.length; index++) {
      const e = entries[index];
      const ends = Array.from(this.segmenter.segment(e.body), s => s.index + s.segment.length);
      let cursor = 0;
      while (cursor < ends.length) {
        await yieldFrame();
        const probe = Math.min(ends.length, cursor + 4096);
        const part = {e, index, offset:cursor ? ends[cursor-1] : 0, end:ends[probe-1]};
        body.insertAdjacentHTML('beforeend', this.render(part));
        const node = body.lastElementChild;
        const prose = node.querySelector('p');
        if (!fits(node)) {
          // Probe actual CSS line breaks, including punctuation and fallback fonts.
          let lo = cursor, hi = probe;
          while (lo < hi) {
            const mid = Math.ceil((lo + hi) / 2);
            prose.textContent = e.body.slice(part.offset, ends[mid-1]);
            if (fits(node)) lo = mid;
            else hi = mid - 1;
          }
          part.end = ends[lo-1] ?? 0;
          prose.textContent = e.body.slice(part.offset, part.end);
          if (pages.at(-1).length && (lo === cursor ||
              prose.offsetHeight < 1.8 * parseFloat(getComputedStyle(prose).lineHeight))) {
            next();
            continue;
          }
          if (lo === cursor) throw new Error('JOURNAL_LAYOUT_OVERFLOW');
          cursor = lo;
        } else cursor = probe;
        pages.at(-1).push(part);
        if (cursor < ends.length) next();
      }
      for (const photo of e.attachments) {
        const part = {e, index, offset:e.body.length, photo};
        body.insertAdjacentHTML('beforeend', this.render(part));
        const node = body.lastElementChild;
        if (!fits(node)) { next(); body.append(node); }
        pages.at(-1).push(part);
      }
    }
    body.replaceChildren();
    this.keys = keys;
    this.pages = pages;
    return pages;
  }
};
