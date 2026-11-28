(function () {
  var el = document.getElementById('gibframework-wisecp-data');
  if (!el) return;
  var map = null;
  try {
    map = JSON.parse(el.getAttribute('data-records') || 'null');
  } catch (e) {
    return;
  }
  if (!map || typeof map !== 'object') return;
  document.querySelectorAll('a[href*="invoice"]').forEach(function (link) {
    var href = link.getAttribute('href') || '';
    var m = /(?:invoices?(?:\/detail|-detail)?\/|invoice_id=|id=)(\d+)/i.exec(href);
    var r = m && map[m[1]];
    if (!r || !link.parentNode || link.parentNode.querySelector('.gibframework-wisecp-btn')) return;
    var wrap = document.createElement('span');
    wrap.className = 'gibframework-wisecp-wrap';
    var a = document.createElement('a');
    a.className = 'gibframework-wisecp-btn';
    a.href = r.url;
    a.target = '_blank';
    a.rel = 'noopener';
    a.textContent = 'Resmi Fatura';
    wrap.appendChild(a);
    if (r.code) {
      var span = document.createElement('span');
      span.className = 'gibframework-wisecp-code';
      span.title = 'Fatura görüntüleme erişim kodunuz';
      span.textContent = r.code;
      wrap.appendChild(span);
    }
    link.insertAdjacentElement('afterend', wrap);
  });
})();
