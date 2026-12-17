// Menu mobile
const burger = document.getElementById('burger');
if (burger) burger.addEventListener('click', () => document.getElementById('menu').classList.toggle('open'));
// Confirmation avant action sensible
document.querySelectorAll('form[data-confirm]').forEach((f) =>
  f.addEventListener('submit', (e) => { if (!confirm(f.dataset.confirm)) e.preventDefault(); }));
document.querySelectorAll('select[data-autosubmit]').forEach((s) => s.addEventListener('change', () => s.form.submit()));
// Apparition discrète des éléments
const io = 'IntersectionObserver' in window ? new IntersectionObserver((es) => es.forEach((e) => { if (e.isIntersecting) { e.target.classList.add('in'); io.unobserve(e.target); } }), { threshold: 0.1 }) : null;
document.querySelectorAll('.reveal').forEach((el) => (io ? io.observe(el) : el.classList.add('in')));

// Upload d'image produit depuis le PC (panel staff)
const imgFile = document.getElementById('imgfile');
if (imgFile) imgFile.addEventListener('change', async () => {
  const f = imgFile.files[0]; if (!f) return;
  const msg = document.getElementById('imgmsg'); msg.textContent = 'Envoi en cours…';
  const fd = new FormData(); fd.append('image', f);
  try {
    const r = await fetch('/admin/upload', { method: 'POST', headers: { 'x-csrf-token': imgFile.dataset.csrf }, body: fd });
    const j = await r.json().catch(() => ({}));
    if (!r.ok) throw new Error(j.error || 'Envoi refusé');
    document.getElementById('imgurl').value = j.url;
    const pv = document.getElementById('imgpreview'); pv.src = j.url; pv.hidden = false;
    msg.textContent = '✅ Image envoyée — pensez à cliquer sur « Enregistrer ».';
  } catch (e) { msg.textContent = '❌ ' + e.message; }
});
