// Shared by the round-1 redesign mockups: Geist font, an icon sprite, and a sample PDF page.
(function () {
  const css = document.createElement('style');
  css.textContent = `
  @font-face{font-family:Geist;src:url(fonts/Geist-Regular.ttf);font-weight:400}
  @font-face{font-family:Geist;src:url(fonts/Geist-Medium.ttf);font-weight:500}
  @font-face{font-family:Geist;src:url(fonts/Geist-SemiBold.ttf);font-weight:600}
  svg.i{width:18px;height:18px;fill:none;stroke:currentColor;stroke-width:1.7;stroke-linecap:round;stroke-linejoin:round;flex:none}
  @media (prefers-reduced-motion:reduce){*,*::before,*::after{transition:none!important;animation:none!important}}`;
  document.head.appendChild(css);

  const P = {
    pointer: 'M7.9 17.6a1.2 1.2 0 0 0 2.2.3l2.1-3.1 4.9 4.9a1.1 1.1 0 0 0 1.5 0l1-1a1.1 1.1 0 0 0 0-1.5l-4.9-4.9 3.1-2.1a1.2 1.2 0 0 0-.3-2.2L4 4l3.9 13.6z',
    text: 'M6 5h12M12 5v14M9.5 19h5',
    highlight: 'M4 20h4L18.5 9.5a2.8 2.8 0 0 0-4-4L4 16v4M13.5 6.5l4 4M14 20h6',
    draw: 'M3 17c3-3 4-9 7-9s1 8 4 8 3-5 7-5',
    note: 'M8 9h8M8 13h5M18 4a3 3 0 0 1 3 3v8a3 3 0 0 1-3 3h-5l-5 3v-3H6a3 3 0 0 1-3-3V7a3 3 0 0 1 3-3z',
    image: 'M15 8h.01M4 6a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2zM4 15l4-4c.9-.9 2.1-.9 3 0l5 5M14 14l1-1c.9-.9 2.1-.9 3 0l2 2',
    shape: 'M5 5h14v14H5z',
    sign: 'M3 17c3.3-3.3 5-6 5-8 0-3-1-3-2-3S4 7 4 9c0 2 1.7 4.9 2.5 6 1.5 2 2.5 2.5 3.5 1l2-3c.3 2.7 1.3 4 3 4 .5 0 2.6-2 3-2 .5 0 1.5.7 3 2',
    form: 'M4 5h16v14H4zM8 10h8M8 14h5',
    pages: 'M8 4h10a2 2 0 0 1 2 2v10M6 8h9a1 1 0 0 1 1 1v10a1 1 0 0 1-1 1H6a1 1 0 0 1-1-1V9a1 1 0 0 1 1-1z',
    merge: 'M7 18V6M17 18V6M7 12h10M14 9l3 3-3 3',
    rotate: 'M19.9 11a8 8 0 1 0-.5 4M20 20v-5h-5',
    trash: 'M4 7h16M10 11v6M14 11v6M5 7l1 12a2 2 0 0 0 2 2h8a2 2 0 0 0 2-2l1-12M9 7V4h6v3',
    crop: 'M8 4v12a1 1 0 0 0 1 1h12M4 8h12a1 1 0 0 1 1 1v12',
    lock: 'M6 11h12v9H6zM8 11V7a4 4 0 0 1 8 0v4',
    compress: 'M4 9h5V4M20 9h-5V4M4 15h5v5M20 15h-5v5',
    ocr: 'M4 8V6a2 2 0 0 1 2-2h2M4 16v2a2 2 0 0 0 2 2h2M16 4h2a2 2 0 0 1 2 2v2M16 20h2a2 2 0 0 0 2-2v-2M8 9h8M8 12h8M8 15h5',
    redact: 'M4 6h16v4H4zM4 14h10v4H4z',
    hash: 'M5 9h14M5 15h14M11 4L7 20M17 4l-4 16',
    eraser: 'M19 20H8.5l-4.2-4.3a1 1 0 0 1 0-1.4l10-10a1 1 0 0 1 1.4 0l5 5a1 1 0 0 1 0 1.4L12.5 20M18 13.3L11.7 7',
    measure: 'M4 15l11-11 5 5-11 11zM8 11l2 2M11 8l2 2M14 5l2 2',
    open: 'M5 19l2.8-7.4a1 1 0 0 1 .9-.6H21a1 1 0 0 1 1 1.2l-1 5.2a2 2 0 0 1-2 1.6H5zm0 0a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2h4l3 3h7a2 2 0 0 1 2 2v2',
    save: 'M12 4v11M7.5 10.5L12 15l4.5-4.5M5 19h14',
    print: 'M17 17h2a2 2 0 0 0 2-2v-4a2 2 0 0 0-2-2H5a2 2 0 0 0-2 2v4a2 2 0 0 0 2 2h2M17 9V5a2 2 0 0 0-2-2H9a2 2 0 0 0-2 2v4M7 13h10v8H7z',
    undo: 'M9 14L5 10l4-4M5 10h11a4 4 0 1 1 0 8h-1',
    redo: 'M15 14l4-4-4-4M19 10H8a4 4 0 1 0 0 8h1',
    search: 'M10 17a7 7 0 1 0 0-14 7 7 0 0 0 0 14zM21 21l-6-6',
    settings: 'M4 6h8M16 6h4M4 12h2M10 12h10M4 18h11M19 18h1M14 4v4M8 10v4M17 16v4',
    plus: 'M12 5v14M5 12h14',
    minus: 'M5 12h14',
    x: 'M18 6L6 18M6 6l12 12',
    chevron: 'M6 9l6 6 6-6',
    chevronR: 'M9 6l6 6-6 6',
    sidebar: 'M4 6a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2zM9 4v16',
    dots: 'M5 12h.01M12 12h.01M19 12h.01',
    check: 'M5 12l5 5L20 7',
    outline: 'M9 6h11M9 12h11M9 18h11M5 6h.01M5 12h.01M5 18h.01',
    single: 'M7 3h10v18H7z',
    grid: 'M4 4h7v7H4zM13 4h7v7h-7zM4 13h7v7H4zM13 13h7v7h-7z',
    two: 'M3 5h8v14H3zM13 5h8v14h-8z',
    sun: 'M12 16a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM3 12h1M12 3v1M20 12h1M12 20v1M5.6 5.6l.7.7M18.4 5.6l-.7.7M17.7 17.7l.7.7M6.3 17.7l-.7.7',
    file: 'M14 3v4a1 1 0 0 0 1 1h4M17 21H7a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h7l5 5v11a2 2 0 0 1-2 2z',
    sparkle: 'M12 3l1.9 5.1L19 10l-5.1 1.9L12 17l-1.9-5.1L5 10l5.1-1.9z',
    share: 'M12 4v12M8 8l4-4 4 4M5 14v4a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2v-4',
    fit: 'M4 8V6a2 2 0 0 1 2-2h2M4 16v2a2 2 0 0 0 2 2h2M16 4h2a2 2 0 0 1 2 2v2M16 20h2a2 2 0 0 0 2-2v-2',
    home: 'M5 12l-2 0 9-9 9 9-2 0M5 12v7a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2v-7M9 21v-6h6v6',
    stamp: 'M21 17.9V21H3v-3.1a1 1 0 0 1 .9-1L9 16v-2.5c0-.8-.4-1.5-1-2a4 4 0 1 1 8 0c-.6.5-1 1.2-1 2V16l5.1.9a1 1 0 0 1 .9 1z',
    outline: 'M9 6h11M9 12h11M9 18h11M5 6h.01M5 12h.01M5 18h.01',
    single: 'M7 3h10a1 1 0 0 1 1 1v16a1 1 0 0 1-1 1H7a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1z',
    scroll: 'M7 3h10v7H7zM7 14h10v7H7z',
    twopage: 'M3 5h8v14H3zM13 5h8v14h-8z',
    fitw: 'M4 12h16M7 9l-3 3 3 3M17 9l3 3-3 3',
    rotl: 'M4.1 13a8 8 0 1 0 .5-4M4 4v5h5',
    line: 'M5 19L19 5M14 5h5v5',
    measure: 'M3 17l14-14 4 4-14 14zM7 13l2 2M10 10l2 2M13 7l2 2',
    eraser: 'M19 20H8.5l-4.2-4.3a1 1 0 0 1 0-1.4l10-10a1 1 0 0 1 1.4 0l5 5a1 1 0 0 1 0 1.4L12 20M17.5 13.5L11 7',
    up: 'M12 19V5M6 11l6-6 6 6',
    down: 'M12 5v14M6 13l6 6 6-6',
    insert: 'M14 3v4a1 1 0 0 0 1 1h4M17 21H7a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h7l5 5v11a2 2 0 0 1-2 2zM12 11v6M9 14h6',
    extract: 'M14 3v4a1 1 0 0 0 1 1h4M17 21H7a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h7l5 5v11a2 2 0 0 1-2 2zM9 14h6M13 11l3 3-3 3',
    straighten: 'M4 7l4-3 12 3-2 13-12-2zM9 11l2 2 4-4',
    transform: 'M4 4h6v6H4zM14 14h6v6h-6zM10 7h4a3 3 0 0 1 3 3v4',
    chevd: 'M6 9l6 6 6-6',
    chevr: 'M9 6l6 6-6 6',
    reply: 'M10 9L5 13l5 4M5 13h9a5 5 0 0 1 5 5v1',
    info: 'M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zM12 11v5M12 8h.01',
    eye: 'M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7S2 12 2 12zM12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6z',
    clock: 'M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zM12 7v5l3 3'
  };
  window.icon = (n, cls) => `<svg class="i ${cls || ''}" viewBox="0 0 24 24"><path d="${P[n] || ''}"/></svg>`;
  document.addEventListener('DOMContentLoaded', () => {
    document.querySelectorAll('[data-i]').forEach(el => el.insertAdjacentHTML('afterbegin', icon(el.dataset.i)));
  });

  // A realistic sample page: a residential lease, with an existing highlight, a sticky note and a signature field.
  window.samplePage = (accent) => `
  <div class="pdf-page">
    <div class="pp-head"><b>RESIDENTIAL LEASE AGREEMENT</b><span>Page 2 of 6</span></div>
    <h3>4. Rent and Security Deposit</h3>
    <p>The Tenant agrees to pay a monthly rent of <mark style="background:${accent}33;box-shadow:inset 0 -2px 0 ${accent}">$2,150.00, due on the first day of each calendar month</mark>, payable by bank transfer to the account designated by the Landlord in writing.</p>
    <p>A security deposit of $4,300.00 shall be paid upon signing. The deposit will be returned within thirty (30) days after the end of the lease, less any lawful deductions for unpaid rent or damage beyond normal wear and tear.</p>
    <h3>5. Term</h3>
    <p>This lease begins on <u>January 1, 2027</u> and ends on December 31, 2027. Either party may end the lease early with sixty (60) days written notice, subject to the conditions set out in Section 11.</p>
    <h3>6. Utilities and Maintenance</h3>
    <p>The Tenant is responsible for electricity, internet and gas. The Landlord is responsible for water, building insurance, and repairs to the structure, roof, plumbing and heating systems, except where damage is caused by the Tenant.</p>
    <div class="pp-note"><b>N</b><span>Check with Dana if the parking spot is included</span></div>
    <div class="pp-sign">
      <div><div class="pp-sigline" style="--a:${accent}"><span>Sign here</span></div><small>Tenant signature</small></div>
      <div><div class="pp-sigline filled"><svg viewBox="0 0 160 40"><path d="M6 30c10-14 16-22 20-18s-6 18 2 14 12-20 18-16-4 16 4 14 10-10 14-8 2 10 10 6 14-12 22-10 20 4 50 0" fill="none" stroke="#1d2b4f" stroke-width="2" stroke-linecap="round"/></svg></div><small>Landlord signature</small></div>
    </div>
  </div>`;

  window.pageCss = `
  .pdf-page{width:612px;min-height:792px;background:#fff;padding:56px 64px;font-family:Georgia,'Times New Roman',serif;color:#222;font-size:13.5px;line-height:1.62;position:relative}
  .pdf-page .pp-head{display:flex;justify-content:space-between;font-family:Geist,sans-serif;font-size:11px;letter-spacing:.08em;color:#666;border-bottom:1px solid #ddd;padding-bottom:10px;margin-bottom:22px}
  .pdf-page h3{font-size:14.5px;margin:18px 0 6px}
  .pdf-page p{margin:0 0 10px;text-align:justify}
  .pdf-page mark{color:inherit;padding:1px 0}
  .pp-note{position:absolute;right:18px;top:318px;display:flex;align-items:flex-start;gap:8px;font-family:Geist,sans-serif}
  .pp-note b{width:24px;height:24px;border-radius:6px 6px 6px 2px;background:#F7D560;color:#5a4708;font-size:11px;display:grid;place-items:center;box-shadow:0 2px 6px rgba(80,60,0,.3);flex:none;order:2}
  .pp-note span{display:none;width:180px;background:#FFF6D6;border:1px solid #EBD98F;border-radius:8px;padding:9px 11px;font-size:12px;line-height:1.4;color:#4a3f14;box-shadow:0 8px 20px -8px rgba(80,60,0,.4)}
  .pp-note:hover span{display:block}
  .pp-note b{cursor:pointer}
  .pp-sign{display:flex;gap:48px;margin-top:40px}
  .pp-sign>div{flex:1}
  .pp-sigline{height:52px;border-bottom:1.5px solid #333;display:flex;align-items:flex-end}
  .pp-sigline span{font-family:Geist,sans-serif;font-size:12px;font-weight:500;color:var(--a);background:color-mix(in srgb,var(--a) 10%,#fff);border:1.5px dashed var(--a);border-radius:6px;padding:8px 14px;margin-bottom:6px}
  .pp-sigline svg{width:160px;height:44px}
  .pp-sign small{font-family:Geist,sans-serif;font-size:11px;color:#777}`;

  // Tiny page thumbnail (blank lines) for sidebars.
  window.thumb = (n, active) => `<div class="thumb ${active ? 'on' : ''}"><div class="tp">${'<i></i>'.repeat(n % 2 ? 9 : 7)}</div><span>${n}</span></div>`;
})();
