// 仅在用户于弹窗中点击"在此页启用"后注入。监听 DOM 变化,防抖后提取题目,交给 background 转发到本机桥。
(function () {
  if (window.__studiaActive) return; window.__studiaActive = true;
  const sent = new Set(); let timer = null;
  const key = q => q.stem + '|' + q.options.map(o => o.text).sort().join('|');

  function scan(force) {
    const { questions, diagnostics } = StudiaExtractor.extract(document, location.href);
    chrome.runtime.sendMessage({ type: 'diag', diagnostics, count: questions.length });
    for (const q of questions) {
      const k = key(q);
      if (!force && sent.has(k)) continue;      // 页面端先去重,桌面端还会按 SHA-256 再去重
      sent.add(k);
      chrome.runtime.sendMessage({ type: 'question', question: q });
    }
  }
  const obs = new MutationObserver(() => { clearTimeout(timer); timer = setTimeout(() => scan(false), 800); });
  obs.observe(document.body, { childList: true, subtree: true, characterData: true });
  chrome.runtime.onMessage.addListener(m => { if (m.type === 'scan-now') scan(true); if (m.type === 'stop') { obs.disconnect(); window.__studiaActive = false; } });
  scan(false);
})();
