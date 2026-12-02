import type { ReactNode } from 'react'
import './Panel.css'

type PanelProps = {
  title: string
  icon?: ReactNode
  action?: ReactNode
  className?: string
  children: ReactNode
}

/** White dashboard card with a title row. Every dashboard widget renders inside one. */
export function Panel({ title, icon, action, className, children }: PanelProps) {
  return (
    <section className={`panel${className ? ` ${className}` : ''}`}>
      <header className="panel__header">
        <h2 className="panel__title">
          {icon}
          {title}
        </h2>
        {action}
      </header>
      <div className="panel__body">{children}</div>
    </section>
  )
}
