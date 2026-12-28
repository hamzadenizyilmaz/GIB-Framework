export function CategoryBadge({ category }) {
  const tone = category === 'Mali Mühür' ? 'primary'
    : category === 'E-İmza (NES)' ? 'success'
      : category === 'Test Sertifikası' ? 'warning' : 'secondary';
  return <span className={`badge text-bg-${tone}`}>{category || 'Sertifika'}</span>;
}

export const DaysBadge = ({ valid, days }) => (
  <span className={`badge text-bg-${!valid ? 'danger' : days <= 30 ? 'warning' : 'light border'}`}>{valid ? `${days} gün` : 'Geçersiz'}</span>
);
