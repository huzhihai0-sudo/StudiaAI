// 通用 DOM 适配器。纯函数,便于在 jsdom 中测试。无法识别时返回诊断信息,而不是猜测。
(function (root) {
  const clean = s => (s || '').replace(/\s+/g, ' ').trim();
  const LABEL = /^\s*[\(（]?([A-Ha-h])[\)）\.\、．:：]\s*/;

  // 适配器 1:页面显式标注 data-studia-question(自建测试页/可控页面最可靠)
  function attrAdapter(doc) {
    return [...doc.querySelectorAll('[data-studia-question]')].map(el => {
      const stem = clean(el.querySelector('[data-studia-stem]')?.textContent);
      const options = [...el.querySelectorAll('[data-studia-option]')].map((o, i) => {
        const t = clean(o.textContent); const m = t.match(LABEL);
        return { label: m ? m[1].toUpperCase() : String.fromCharCode(65 + i), text: m ? t.replace(LABEL, '') : t };
      });
      return { adapter: 'attr', stem, options, type: el.getAttribute('data-studia-type') || (options.length ? 'SingleChoice' : 'Unknown') };
    });
  }

  // 适配器 2:通用 radio/checkbox 组 —— 以含 ≥2 个同名输入的最小祖先作为题目容器
  function radioAdapter(doc) {
    const groups = new Map();
    doc.querySelectorAll('input[type=radio][name],input[type=checkbox][name]').forEach(i => {
      (groups.get(i.type + ':' + i.name) || groups.set(i.type + ':' + i.name, []).get(i.type + ':' + i.name)).push(i);
    });
    const out = [];
    for (const [key, inputs] of groups) {
      if (inputs.length < 2) continue;
      let c = inputs[0].parentElement;
      while (c && ![...inputs].every(i => c.contains(i))) c = c.parentElement;
      if (!c) continue;
      const options = inputs.map((i, k) => {
        const lab = (i.id && doc.querySelector(`label[for="${CSS.escape(i.id)}"]`)) || i.closest('label') || i.parentElement;
        const t = clean(lab?.textContent); const m = t.match(LABEL);
        return { label: m ? m[1].toUpperCase() : String.fromCharCode(65 + k), text: m ? t.replace(LABEL, '') : t };
      }).filter(o => o.text);
      // 题干:容器内、第一个输入之前的文本
      const clone = c.cloneNode(true);
      clone.querySelectorAll('label,input,button,select,script,style').forEach(n => n.remove());
      const stem = clean(clone.textContent) || clean(c.querySelector('legend,h1,h2,h3,h4,p')?.textContent);
      out.push({ adapter: 'radio', stem, options, type: key.startsWith('checkbox') ? 'MultiChoice' : 'SingleChoice' });
    }
    return out;
  }

  const ADAPTERS = [attrAdapter, radioAdapter];

  function extract(doc, url) {
    const found = []; const diag = [];
    for (const a of ADAPTERS) {
      try { found.push(...a(doc).filter(q => q.stem && q.stem.length >= 2)); }
      catch (e) { diag.push(`${a.name} 出错: ${e.message}`); }
    }
    if (!found.length) diag.push('未识别到题目:页面可能使用 iframe/Shadow DOM/Canvas,或结构不受支持。可改用手动粘贴。');
    const frames = doc.querySelectorAll('iframe').length;
    if (frames) diag.push(`页面含 ${frames} 个 iframe,跨域 iframe 内的题目无法读取。`);
    return { questions: found.map(q => ({ stem: q.stem, options: q.options, type: q.type, url, confidence: q.adapter === 'attr' ? 0.95 : 0.7 })), diagnostics: diag };
  }

  const api = { extract, attrAdapter, radioAdapter };
  if (typeof module !== 'undefined') module.exports = api; else root.StudiaExtractor = api;
})(typeof self !== 'undefined' ? self : this);
