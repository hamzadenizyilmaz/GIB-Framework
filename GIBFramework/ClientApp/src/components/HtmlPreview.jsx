export function HtmlPreview({ html, title, ...props }) {
  return <iframe {...props} title={title || 'Belge önizleme'} sandbox="" srcDoc={html || ''} />;
}
