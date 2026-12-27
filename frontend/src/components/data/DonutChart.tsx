import { useId, useState } from 'react'
import { formatPercentText } from '../../utils/money.ts'
import { DONUT, donutArcs } from './donutGeometry.ts'
import './DonutChart.css'

/** One part of the whole. Every text comes from the caller, already formatted; the share is the server's. */
export type DonutSlice = {
  id: string
  label: string
  /** The part's amount, formatted, e.g. "₱6,500.00". */
  amount: string
  /** Its share as the API sends it, one decimal, e.g. "83.3". Sizes the arc and is shown as "83.3%". */
  percent: string
}

type DonutChartProps = {
  /** Names the chart (shown above it, and for screen readers), e.g. "Cost distribution". */
  title: string
  /** In the order to draw them, clockwise from twelve o'clock; their colours follow this order. */
  slices: readonly DonutSlice[]
  /** Shown in the centre while no part is highlighted, e.g. { label: 'Total', amount: '₱7,800.00' }. */
  total: { label: string; amount: string }
  /** The visually hidden table's column headers (the text alternative). */
  columns: { item: string; amount: string; percent: string }
}

/**
 * A part-to-whole ring drawn as plain SVG (C12): the total in the centre and a legend with each part's amount and
 * share. Pointing at a part, or focusing its legend entry, shows that part in the centre and fades the others. The
 * shares are the server's: nothing is added up here. A visually hidden table carries every figure for screen
 * readers. Four fixed colour slots from the page's variables, then a neutral grey; a 0% part is listed, not drawn.
 */
export function DonutChart({ title, slices, total, columns }: DonutChartProps) {
  const titleId = useId()
  const [active, setActive] = useState<number | null>(null)
  const arcs = donutArcs(slices.map((s) => s.percent))
  const shown = active === null ? null : slices[active]
  const centre = DONUT.size / 2

  return (
    <figure className={`donut-chart${active === null ? '' : ' donut-chart--focused'}`}>
      <figcaption id={titleId} className="donut-chart__title">
        {title}
      </figcaption>
      <div className="donut-chart__body">
        <svg
          className="donut-chart__svg"
          viewBox={`0 0 ${DONUT.size} ${DONUT.size}`}
          role="img"
          aria-labelledby={titleId}
          onPointerLeave={() => setActive(null)}
        >
          <circle className="donut-chart__track" cx={centre} cy={centre} r={(DONUT.outer + DONUT.inner) / 2} strokeWidth={DONUT.outer - DONUT.inner} />
          {arcs.map((arc) =>
            arc.path === null ? null : (
              <path
                key={slices[arc.index].id}
                className={`donut-chart__slice donut-chart__slice--${arc.slot}${active === arc.index ? ' donut-chart__slice--active' : ''}`}
                d={arc.path}
                fillRule="evenodd"
                onPointerEnter={() => setActive(arc.index)}
              />
            ),
          )}
          <g aria-hidden="true">
            <text className="donut-chart__centre-value" x={centre} y={centre - 2} textAnchor="middle">
              {shown ? shown.amount : total.amount}
            </text>
            <text className="donut-chart__centre-label" x={centre} y={centre + 18} textAnchor="middle">
              {shown ? formatPercentText(shown.percent) : total.label}
            </text>
          </g>
        </svg>
        <ul className="donut-chart__legend">
          {slices.map((slice, index) => (
            <li
              key={slice.id}
              className={`donut-chart__key${active === index ? ' donut-chart__key--active' : ''}`}
              tabIndex={0}
              onPointerEnter={() => setActive(index)}
              onPointerLeave={() => setActive(null)}
              onFocus={() => setActive(index)}
              onBlur={() => setActive(null)}
            >
              <span className={`donut-chart__swatch donut-chart__slice--${arcs[index].slot}`} aria-hidden="true" />
              <span className="donut-chart__key-label">{slice.label}</span>
              <span className="donut-chart__key-amount">{slice.amount}</span>
              <span className="donut-chart__key-percent">{formatPercentText(slice.percent)}</span>
            </li>
          ))}
        </ul>
      </div>
      {/* The wrapper is hidden, not the table: a table ignores a 1px width and would widen the page. */}
      <div className="visually-hidden">
        <table>
          <caption>{title}</caption>
          <thead>
            <tr>
              <th scope="col">{columns.item}</th>
              <th scope="col">{columns.amount}</th>
              <th scope="col">{columns.percent}</th>
            </tr>
          </thead>
          <tbody>
            {slices.map((slice) => (
              <tr key={slice.id}>
                <th scope="row">{slice.label}</th>
                <td>{slice.amount}</td>
                <td>{formatPercentText(slice.percent)}</td>
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr>
              <th scope="row">{total.label}</th>
              <td>{total.amount}</td>
              <td />
            </tr>
          </tfoot>
        </table>
      </div>
    </figure>
  )
}
