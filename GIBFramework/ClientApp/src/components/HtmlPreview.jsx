import { useMemo } from 'react';

function escapeHtml(text) {
  return String(text)
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;')
    .replaceAll("'", '&#39;');
}

function decodeCfEmail(hex) {
  if (!hex || hex.length < 4 || hex.length % 2 !== 0) return '';
  const key = Number.parseInt(hex.slice(0, 2), 16);
  if (!Number.isFinite(key)) return '';
  let out = '';
  for (let i = 2; i < hex.length; i += 2) {
    const byte = Number.parseInt(hex.slice(i, i + 2), 16);
    if (!Number.isFinite(byte)) return '';
    out += String.fromCharCode(byte ^ key);
  }
  return out;
}

const PREVIEW_STYLE = `<style data-gib-preview="1">
html,body{box-sizing:border-box!important;max-width:100%!important;margin:0!important;padding:14px!important;background:#fff!important;overflow-x:auto!important;}
body>table,body>div,body>center>table{margin-left:auto!important;margin-right:auto!important;}
img{max-width:100%!important;height:auto!important;}
</style>`;

function preparePreviewHtml(raw) {
  if (!raw) return '';
  let out = String(raw)
    // Decode Cloudflare Email Obfuscation (<a class="__cf_email__" data-cfemail="...">) inside sandboxed iframe
    .replace(/<a\b[^>]*data-cfemail=["']([0-9a-fA-F]+)["'][^>]*>[\s\S]*?<\/a>/gi, (_, hex) => escapeHtml(decodeCfEmail(hex)))
    .replace(/<span\b[^>]*data-cfemail=["']([0-9a-fA-F]+)["'][^>]*>[\s\S]*?<\/span>/gi, (_, hex) => escapeHtml(decodeCfEmail(hex)))
    .replace(/<script\b[^>]*\/cdn-cgi\/scripts\/[^>]*>[\s\S]*?<\/script>/gi, '');

  if (/<\/head>/i.test(out)) {
    out = out.replace(/<\/head>/i, `${PREVIEW_STYLE}</head>`);
  } else {
    out = `${PREVIEW_STYLE}${out}`;
  }
  return out;
}

export function HtmlPreview({ html, title, ...props }) {
  const srcDoc = useMemo(() => preparePreviewHtml(html), [html]);
  return <iframe {...props} title={title || 'Belge önizleme'} sandbox="" srcDoc={srcDoc} />;
}
