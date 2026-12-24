// Identity comes exclusively from Sites' trusted sign-in headers, never query/body/cookies.
const OWNER_EMAIL = 'hyundongy@gmail.com';
export function adminAccess(user) {
  if (!user?.userId || !user?.email) return 'anonymous';
  return user.email.toLowerCase() === OWNER_EMAIL ? 'allowed' : 'denied';
}
export function pageNumber(value) {
  return typeof value === 'string' && /^[1-9]\d{0,2}$/.test(value) ? Math.min(Number(value), 400) : 1;
}
export async function loadInbox(user, db, page = 1) {
  const access = adminAccess(user);
  if (access !== 'allowed') return { access, rows: [], total: 0 };
  if (!db) throw Error('database unavailable');
  const count = await db.prepare('SELECT COUNT(*) AS total FROM feedback').first();
  const result = await db.prepare('SELECT id, content, reply_to, version, created FROM feedback ORDER BY created DESC, id DESC LIMIT 25 OFFSET ?').bind((page - 1) * 25).all();
  return { access, rows: result.results, total: Number(count?.total ?? 0) };
}
// Browsers set Sec-Fetch-Site themselves, so another site cannot forge a same-origin delete.
export async function handleDelete(request, user, db) {
  const reply = (status, message) => new Response(message, { status, headers: { 'Content-Type': 'text/plain; charset=utf-8', 'Cache-Control': 'no-store' } });
  if (adminAccess(user) !== 'allowed' || request.headers.get('sec-fetch-site') !== 'same-origin') return reply(403, '삭제할 권한이 없어요.');
  let form;
  try { form = await request.formData(); } catch { return reply(400, '삭제 요청을 확인하지 못했어요.'); }
  const id = form.get('id');
  if (typeof id !== 'string' || !/^[a-f0-9]{32}$/.test(id)) return reply(400, '삭제할 의견을 확인하지 못했어요.');
  try { await db.prepare('DELETE FROM feedback WHERE id = ?').bind(id).run(); }
  catch { return reply(503, '삭제하지 못했어요. 잠시 뒤 다시 시도해주세요.'); }
  const page = pageNumber(form.get('page'));
  return new Response(null, { status: 303, headers: { Location: page > 1 ? `/admin?page=${page}` : '/admin', 'Cache-Control': 'no-store' } });
}
