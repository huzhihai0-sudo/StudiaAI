const $ = id => document.getElementById(id);
async function status() {
  const { last, diag, count } = await chrome.storage.local.get(['last', 'diag', 'count']);
  $('s').textContent = `识别题数: ${count ?? '-'}\n上次发送: ${last ? (last.ok ? '成功' : '失败 ' + (last.error || '')) : '-'}\n${(diag || []).join('\n')}`;
}
chrome.storage.local.get(['port', 'token']).then(v => { $('port').value = v.port || ''; $('token').value = v.token || ''; });
$('save').onclick = () => chrome.storage.local.set({ port: $('port').value.trim(), token: $('token').value.trim() });
async function tab() { return (await chrome.tabs.query({ active: true, currentWindow: true }))[0]; }
$('on').onclick = async () => { const t = await tab();   // activeTab:仅当前标签页、仅本次用户点击授权
  try { await chrome.scripting.executeScript({ target: { tabId: t.id }, files: ['extractor.js', 'content.js'] }); }
  catch (e) { $('s').textContent = '当前页面不允许注入: ' + e.message; return; } setTimeout(status, 1200); };
$('scan').onclick = async () => { chrome.tabs.sendMessage((await tab()).id, { type: 'scan-now' }).catch(() => $('s').textContent = '请先点"在此页启用"'); setTimeout(status, 1200); };
$('off').onclick = async () => chrome.tabs.sendMessage((await tab()).id, { type: 'stop' }).catch(() => {});
status();
