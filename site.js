{
const $ = (s, r = document) => r.querySelector(s), $$ = (s, r = document) => [...r.querySelectorAll(s)];
const root = document.documentElement, en = () => root.lang === 'en', say = (pt, e) => en() ? e : pt;
const file = (s, ext) => `telas/${en() ? 'en' : 'pt'}/${s}.${ext}`;
const store = (k, v) => { try { localStorage.setItem(k, v); } catch {} };

// ---------- A maré ----------
const seas = new Map();
for (const el of $$('.scene')) {
  const back = $(':scope>.back', el), front = $(':scope>.front', el), boat = $('.boat', el), big = el.matches('.hero,.end');
  seas.set(el, new Mare.Sea(el, { back, front, boat, floats: el === $('.hero'), sink: el.matches('.end') ? -58 : 24, tint: JSON.parse(el.dataset.tint), depth: el.matches('.tide') ? .66 : el.matches('.end') ? .72 : big ? .58 : .5, use: el.matches('.sea') ? .06 : .12, seed: seas.size * 3 }));
}
for (const el of $$('.band')) new Mare.Sea(el, { back: $('.back', el), tint: JSON.parse(el.dataset.tint), depth: 1, use: .2, seed: Math.random() * 40 });
$$('[data-mark]').forEach(c => Mare.mark(c, +c.dataset.mark));

// ---------- O Início ao vivo ----------
const TINT = { ok: [[0, 120, 190], [0, 160, 140], [50, 70, 180]], hot: [[255, 120, 0], [220, 60, 20], [120, 40, 90]], very: [[255, 30, 0], [200, 0, 40], [120, 0, 60]], sol: [[255, 120, 30], [235, 40, 130], [130, 40, 200]], fogo: [[255, 130, 20], [235, 60, 20], [200, 160, 60]], prisma: [[60, 220, 90], [40, 110, 255], [230, 50, 70]] };
const word = (c, hot, very) => c >= very ? say('Muito quente', 'Very hot') : c >= hot ? say('Quente', 'Hot') : 'Normal';
function live(box, sea) {
  const o = k => $(`[data-o=${k}]`, box), st = { use: 12, fan: 0, light: '', cpu: 41, gpu: 43, rpm: 761, wob: Math.random() * 9 };
  const text = (n, t) => { if (n.textContent !== t) n.textContent = t; };
  st.tick = first => {
    st.wob += .2; const u = first === 'only' ? st.use : Math.min(100, Math.max(0, st.use + Math.sin(st.wob) * 1.2));
    const cool = [0, 3, 0, -4][st.fan], to = { cpu: 35 + u * .59 + cool * (u / 60), gpu: 38 + u * .4 + cool * (u / 60), rpm: [620 + u * 11, 480 + u * 9, 640 + u * 12.5, 980 + u * 13][st.fan] }, e = first ? 1 : .16;
    for (const k in to) st[k] += (to[k] - st[k]) * e;
    const c = Math.round(st.cpu), g = Math.round(st.gpu), very = c >= 90;
    text(o('title'), very ? say('1 coisa para você ver', '1 thing for you to see') : say('Tudo certo com o seu PC', 'Your PC is all good'));
    text(o('sub'), very ? say(`Processador muito quente: ${c} °C`, `Processor very hot: ${c} °C`) : say('Nenhum aviso e espaço livre nos discos.', 'No warnings and free space on the drives.'));
    text(o('cpu'), c + ' °C'); text(o('gpu'), g + ' °C'); text(o('rpm'), Math.round(st.rpm).toLocaleString(root.lang) + ' RPM');
    const p = n => en() ? `${n}% in use` : `${n} % em uso`;
    text(o('cpuw'), `${word(c, 80, 90)}, ${p(Math.round(u))}`); text(o('gpuw'), `${word(g, 80, 87)}, ${p(Math.round(u * .8))}`);
    text(o('rpmw'), st.fan ? say('O Lastro cuida delas', 'Lastro takes care of them') : say('O próprio PC cuida delas', 'The PC takes care of them'));
    const t = st.light || (very ? 'very' : c >= 80 ? 'hot' : 'ok'); if (t !== st.t) { st.t = t; sea.forEach(s => s.color(TINT[t])); }
    sea.forEach(s => s.goal = st.use / 100);
  };
  box.addEventListener('click', e => { const b = e.target.closest('[data-fan]'); if (!b) return; st.fan = +b.dataset.fan; $$('[data-fan]', box).forEach(x => x.setAttribute('aria-pressed', x === b)); sea.forEach(s => s.push(.6, 6)); st.tick(Mare.paused); });
  st.tick(true); return st;
}
const hero = $('.hero'), tide = $('.tide');
const lid = new Mare.Sea($('.lid'), { back: $('.lid .back'), tint: TINT.ok, depth: 1, use: .12, seed: 11 });
const homes = [live($('.lid .home'), [lid, seas.get(hero)]), live($('.big'), [seas.get(tide)])], demo = homes[1];
setInterval(() => { if (!Mare.paused && !document.hidden) homes.forEach(h => h.tick()); }, 200);
const range = $('#uso'), out = $('.ctl [data-o=use]');
const drag = () => { demo.use = +range.value; range.style.setProperty('--p', range.value + '%'); out.textContent = en() ? range.value + '%' : range.value + ' %'; if (Mare.paused) { demo.tick('only'); Mare.wake(); } };
range.addEventListener('input', drag);
const press = (b, g) => $$('button', g).forEach(x => x.setAttribute('aria-pressed', x === b));
$('[data-group=cor]').addEventListener('click', e => { const b = e.target.closest('button'); if (!b) return; press(b, e.currentTarget); demo.light = b.dataset.cor; demo.tick(Mare.paused && 'only'); });
$('[data-group=fundo]').addEventListener('click', e => { const b = e.target.closest('button'); if (!b) return; press(b, e.currentTarget); const s = seas.get(tide); s.aurora = b.dataset.fundo === 'aurora'; tide.classList.toggle('au', s.aurora); s.im = null; s.g.width = s.aurora ? 224 : 96; s.g.height = s.aurora ? 64 : 28; Mare.wake(); });

// ---------- As telas ----------
const near = new IntersectionObserver(es => es.forEach(e => { const v = e.target; v.near = e.isIntersecting; if (v.near) load(v); }), { rootMargin: '1400px' });
const play = new IntersectionObserver(es => es.forEach(e => { const v = e.target; v.shown = e.intersectionRatio > .3; run(v); }), { threshold: [0, .31] });
function load(v) { const s = file(v.dataset.shot, 'mp4'); if (v.getAttribute('src') !== s) { v.poster = file(v.dataset.shot, 'webp'); v.src = s; run(v); } }
function run(v) { if (v.shown && !Mare.paused) { if (v.src) v.play().catch(() => {}); } else v.pause(); }
const videos = $$('video[data-shot]'), imgs = $$('img[data-shot]');
videos.forEach(v => { near.observe(v); play.observe(v); });
document.addEventListener('click', e => {
  const b = e.target.closest('[data-pick]'); if (!b) return;
  const area = b.closest('[data-area]'), v = $('.win video', area), o = $('.open', area); press(b, b.parentElement);
  v.dataset.shot = o.dataset.shot = b.dataset.pick; $('.sr', o).textContent = say('Ampliar: ', 'Enlarge: ') + $(`span[lang=${root.lang}]`, b).textContent; load(v);
});

// ---------- O vídeo de apresentação ----------
// Só baixa depois do clique. Em português é sempre o horizontal: 4K no computador, 1080p no celular.
// Em inglês, tela estreita recebe a versão vertical.
const film = $('[data-film]'), playit = $('.playit'), tall = matchMedia('(max-width: 640px)');
function reel() {
  const f = en() ? `video/lastro${tall.matches ? '-vertical' : ''}-en` : `video/uma-linha-${Math.min(screen.width, screen.height) < 700 ? '1080p' : '4k'}`; if (film.dataset.f === f) return;
  film.dataset.f = f; film.parentElement.classList.toggle('wide', !en()); film.pause(); film.removeAttribute('src'); film.controls = false; film.poster = en() ? f + '.webp' : 'video/uma-linha.webp'; film.load(); playit.hidden = false;
  film.setAttribute('aria-label', say('Vídeo de apresentação do Lastro', 'Lastro presentation video'));
}
playit.addEventListener('click', () => { film.src = film.dataset.f + '.mp4'; film.controls = true; playit.hidden = true; film.play().catch(() => {}); film.focus(); });
// Aparelho que não toca 4K recebe o de 1080p
film.addEventListener('error', () => { if (!film.src || !film.dataset.f.endsWith('-4k')) return; film.dataset.f = 'video/uma-linha-1080p'; film.src = film.dataset.f + '.mp4'; film.play().catch(() => {}); });
// Girar o celular com o vídeo aberto não o recomeça
tall.addEventListener('change', () => { if (!film.src) reel(); });

// ---------- Ampliar ----------
const zoom = $('#zoom'), zv = $('video', zoom); let list = [], at = 0;
function show(i) { at = (i + list.length) % list.length; const s = list[at]; zv.poster = file(s.f, 'webp'); zv.src = file(s.f, 'mp4'); $('p', zoom).textContent = `${s.name()} · ${at + 1}/${list.length}`; if (!Mare.paused) zv.play().catch(() => {}); }
function names() {
  list = [{ f: 'inicio', name: () => say('Início', 'Home') }];
  $$('[data-area]').forEach(a => { const t = $(`.areas a[href="#${a.id}"]`), area = () => t.innerText.trim(), th = $$('[data-pick]', a);
    if (th.length) th.forEach(b => list.push({ f: b.dataset.pick, name: () => `${area()}: ${b.innerText.trim()}` })); else list.push({ f: $('.open', a).dataset.shot, name: area }); });
  list.push({ f: 'instalador', name: () => say('Instalador', 'Installer') });
}
document.addEventListener('click', e => { const o = e.target.closest('.open'); if (!o) return; names(); zoom.showModal(); show(Math.max(0, list.findIndex(s => s.f === o.dataset.shot))); });
zoom.addEventListener('click', e => { const b = e.target.closest('button'); if (b?.dataset.go) show(at + +b.dataset.go); else if (b || e.target === zoom) zoom.close(); });
zoom.addEventListener('keydown', e => { if (e.key === 'ArrowRight') { e.preventDefault(); show(at + 1); } if (e.key === 'ArrowLeft') { e.preventDefault(); show(at - 1); } });
zoom.addEventListener('close', () => zv.pause());

// ---------- Menu das áreas ----------
const menu = $('.areas'), tabs = $$('a', menu);
const spy = new IntersectionObserver(es => es.forEach(e => { if (!e.isIntersecting) return;
  tabs.forEach(a => { const on = a.hash === '#' + e.target.id; a.classList.toggle('on', on); on ? a.setAttribute('aria-current', 'true') : a.removeAttribute('aria-current');
    if (on) menu.scrollTo({ left: a.offsetLeft - menu.clientWidth / 2 + a.offsetWidth / 2, behavior: Mare.paused ? 'auto' : 'smooth' }); }); }), { rootMargin: '-40% 0px -59% 0px' });
$$('[data-area]').forEach(a => spy.observe(a));

// ---------- Idioma ----------
const TITLE = { 'pt-BR': 'Lastro para Windows 11', en: 'Lastro for Windows 11' };
function speak(l) {
  root.lang = l; document.title = TITLE[l]; $$('[data-lang]').forEach(b => b.setAttribute('aria-pressed', b.dataset.lang === l));
  imgs.forEach(i => i.src = file(i.dataset.shot, 'webp')); videos.forEach(v => { if (v.near || v.src) load(v); });
  homes.forEach(h => h.tick('only')); drag(); reel();
}
$$('[data-lang]').forEach(b => b.addEventListener('click', () => { store('lastro-lingua', b.dataset.lang); speak(b.dataset.lang); seas.get(hero).push(.5, 10); }));

// ---------- Movimento ----------
const pause = $('.pause'), still = p => { pause.setAttribute('aria-pressed', p); Mare.pause(p); videos.forEach(run); };
pause.addEventListener('click', () => { still(!Mare.paused); store('lastro-parado', Mare.paused ? '1' : ''); });
let was = ''; try { was = localStorage.getItem('lastro-parado'); } catch {}
speak(root.lang === 'en' ? 'en' : 'pt-BR'); still(Mare.paused || was === '1');
if (/^#video-(pt|en)$/.test(location.hash)) $('#video').scrollIntoView({ behavior: 'instant' });

// ---------- Versão mais nova: o botão passa a baixar direto. Sem resposta, ele abre a página da última versão. ----------
fetch('https://api.github.com/repos/murilaiooo/lastro/releases/latest').then(r => r.ok ? r.json() : Promise.reject()).then(r => {
  const exe = r.assets.find(a => /^Instalar-Lastro-[\d.]+\.exe$/.test(a.name)); if (!exe) return;
  if (exe.browser_download_url.startsWith('https://github.com/murilaiooo/lastro/releases/download/')) $$('[data-dl]').forEach(a => a.href = exe.browser_download_url);
  $$('[data-mb]').forEach(b => b.textContent = Math.round(exe.size / 1048576));
  $$('[data-v]').forEach(b => b.textContent = r.tag_name.replace(/^v/, ''));
}).catch(() => {});
}
