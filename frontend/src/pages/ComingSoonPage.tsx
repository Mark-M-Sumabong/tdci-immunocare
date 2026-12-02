export function ComingSoonPage({ title }: { title: string }) {
  return (
    <div className="coming-soon">
      <h1 className="page-header__title">{title}</h1>
      <p className="page-header__subtitle">This page has not been built yet. The dashboard comes first.</p>
    </div>
  )
}
