// 令牌与端口只存在扩展存储中,页面脚本拿不到。
async function post(question) {
  const { port, token } = await chrome.storage.local.get(['port', 'token']);
  if (!port || !token) return { ok: false, error: '未配置端口/令牌(从 StudiaAI 主窗口复制)' };
  try {
    const r = await fetch(`http://127.0.0.1:${port}/v1/question`, {
      method: 'POST', headers: { 'Content-Type': 'application/json', 'X-Studia-Token': token }, body: JSON.stringify(question) });
    return { ok: r.ok, status: r.status, error: r.ok ? null : await r.text() };
  } catch (e) { return { ok: false, error: '无法连接本机 StudiaAI: ' + e.message }; }
}
chrome.runtime.onMessage.addListener((m, sender, reply) => {
  if (m.type === 'question') { post(m.question).then(r => { chrome.storage.local.set({ last: { at: Date.now(), ...r } }); reply(r); }); return true; }
  if (m.type === 'diag') { chrome.storage.local.set({ diag: m.diagnostics, count: m.count }); }
});
