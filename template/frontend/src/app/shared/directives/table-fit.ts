import {
  ChangeDetectorRef,
  DestroyRef,
  Directive,
  ElementRef,
  afterEveryRender,
  afterNextRender,
  computed,
  inject,
  input,
  signal,
} from '@angular/core';

import {
  COLUMN_PRESETS,
  ColumnPreset,
  isColumnShown,
  TableViewport,
} from '../utils/table-column-meta';

import type { TableColumnPriority, TableColumnType } from '../utils/table-features';

/** 列折叠档位从宽到窄：desktop 显示全部列，tablet 收起 tertiary，mobile 只留 primary。 */
const LEVELS: readonly TableViewport[] = ['desktop', 'tablet', 'mobile'];

/** 没有声明列类型的弹性列（手写表格漏写 `appColumn`）按 `text` 的宽度计下限。 */
const UNDECLARED_MIN = 144;

interface FitBasis {
  width: number;
  ceiling: TableViewport;
}

/**
 * 按表格容器的实际宽度决定列折叠档位并分配列宽，挂在包住表格的容器上。视口档位（`tableViewportSignal()`）
 * 给出上限，容器放不下当前档位的列时再降一档，降下的列进展开详情。
 *
 * 「放得下」只看列类型（`th[appColumn]`）：可见定宽列的宽度加弹性列的下限之和不超过容器宽，与内容和语言无关。
 * 容器变宽或视口上限变化时从上限重新判断；可见列由外部改变（如勾选列随批量操作出现）时同样重新判断。
 * 放得下时余量按类型权重分给各列，主列到上限后让给其他列（`growColumns`），写进表头的 `--column-flex-width`；
 * 表格下限写进 `--table-min-width`。最窄一档不设下限，放不下时定宽列保持下限、弹性列按下限比例压缩（`splitSpareWidth`）。实际档位写在容器的 `data-table-fit` 上。
 */
@Directive({
  selector: '[appTableFit]',
  exportAs: 'appTableFit',
  host: { '[attr.data-table-fit]': 'level()' },
})
export class TableFit {
  /**
   * 视口档位，作为折叠的上限。不设为必填：宿主表格在自身的 computed 里读 `level`，
   * 视图首次检查时绑定可能还没写入，必填输入此时会抛 NG0950。
   */
  readonly ceiling = input<TableViewport>('desktop', { alias: 'appTableFit' });

  private readonly host: HTMLElement = inject(ElementRef).nativeElement;
  private readonly fitted = signal<TableViewport>('desktop');
  /** 容器宽度由 ResizeObserver 写入；只看宽度，行数变化引起的高度变化不算。 */
  private width = 0;
  /** 上一次判断所依据的事实；与当前不同就从上限重新判断。 */
  private basis: FitBasis | undefined;
  /** 上一次检查时的档位与可见列；档位没变而列变了，是外部改了可见列。 */
  private lastLevel: TableViewport | undefined;
  private lastColumns = '';
  private laidOutTable: HTMLTableElement | undefined;
  private layoutKey = '';

  /** 实际采用的档位：视口上限与容器能容纳的档位取较窄的一个。 */
  readonly level = computed(() => narrower(this.ceiling(), this.fitted()));

  /** 手写表格按列优先级决定列是否渲染，与 `tableColumnVisibility` 同一规则。 */
  shows(priority: TableColumnPriority | undefined): boolean {
    return isColumnShown(priority, this.level());
  }

  constructor() {
    // 容器尺寸变化不一定引起 Angular 渲染，这里安排一次，交给下面的检查
    const changeDetector = inject(ChangeDetectorRef);
    const resize = new ResizeObserver(([entry]) => {
      if (entry.contentRect.width !== this.width) {
        this.width = entry.contentRect.width;
        changeDetector.markForCheck();
      }
    });
    afterNextRender(() => resize.observe(this.host));
    inject(DestroyRef).onDestroy(() => resize.disconnect());

    // 唯一的检查入口，每次渲染后一次：表格在 @defer 块里晚于容器出现，可见列变化也只表现为一次普通渲染。
    // 改了档位会再渲染一轮，下一次检查读到的才是按新档位排好的表格。
    afterEveryRender({ mixedReadWrite: () => this.check() });
  }

  private check(): void {
    const table = this.host.querySelector('table');
    const available = table?.parentElement?.clientWidth ?? 0;
    if (!table || !available) {
      return;
    }

    const heads = Array.from(table.tHead?.rows[0]?.cells ?? []);
    const columns = heads.map((cell) => cell.dataset['columnType'] ?? '').join();
    const level = this.level();
    const external = level === this.lastLevel && columns !== this.lastColumns;
    this.lastLevel = level;
    this.lastColumns = columns;

    // 依据量到的可用宽度而不是观察器记下的宽度：两者在同一轮里可能还没对齐
    const basis: FitBasis = { width: available, ceiling: this.ceiling() };
    const changed = external || (this.basis !== undefined && !sameBasis(this.basis, basis));
    this.basis = basis;
    if (changed && this.fitted() !== 'desktop') {
      this.fitted.set('desktop');
      return;
    }

    // 同一宽度、同一组列已经排过就不再量：量宽要先撤掉弹性列宽，会强制一次排版
    const layoutKey = `${available}|${level}|${columns}`;
    if (table === this.laidOutTable && layoutKey === this.layoutKey) return;
    const fits = applyColumnWidths(table, heads, available, level === 'mobile');
    this.laidOutTable = table;
    this.layoutKey = layoutKey;
    if (!fits) {
      const next = LEVELS[LEVELS.indexOf(level) + 1];
      if (next) {
        this.fitted.set(next);
      }
    }
  }
}

/**
 * 把宽度平分给弹性列，各列不低于自己的下限：下限高于平分份额的列取下限，其余列平分剩下的宽度。
 * 总宽不够下限之和时，各列按下限比例缩小。最窄档放不下时用它压缩弹性列。
 */
export function splitSpareWidth(minimums: readonly number[], total: number): number[] {
  const widths = minimums.map(() => 0);
  let open = minimums.map((_, index) => index);
  let remaining = total;
  while (open.length) {
    const share = remaining / open.length;
    const pinned = open.filter((index) => minimums[index] > share);
    if (!pinned.length) {
      for (const index of open) widths[index] = share;
      return widths;
    }
    for (const index of pinned) {
      widths[index] = minimums[index];
      remaining -= minimums[index];
    }
    open = open.filter((index) => !pinned.includes(index));
  }
  if (remaining < 0) {
    const sum = minimums.reduce((acc, value) => acc + value, 0);
    return minimums.map((value) => (value * total) / sum);
  }
  return widths;
}

/** 一列的分宽参数：下限、权重、上限（px，已按根字号缩放）。 */
export interface ColumnShare {
  min: number;
  grow: number;
  max: number;
}

/**
 * 余量按权重分给各列：先都取下限，余量按权重摊开，到上限的列封顶后把多出的部分再分给其余列。
 * 全部封顶后仍有余量（不应出现，主列外的列不封顶）时留给浏览器按比例摊开。
 */
export function growColumns(columns: readonly ColumnShare[], total: number): number[] {
  const widths = columns.map((column) => column.min);
  let spare = total - widths.reduce((sum, value) => sum + value, 0);
  let open = columns.map((_, index) => index).filter((index) => columns[index].grow > 0);
  while (spare > 0.01 && open.length) {
    const weight = open.reduce((sum, index) => sum + columns[index].grow, 0);
    const capped = open.filter(
      (index) => widths[index] + (spare * columns[index].grow) / weight >= columns[index].max,
    );
    if (!capped.length) {
      for (const index of open) widths[index] += (spare * columns[index].grow) / weight;
      return widths;
    }
    for (const index of capped) {
      spare -= columns[index].max - widths[index];
      widths[index] = columns[index].max;
    }
    open = open.filter((index) => !capped.includes(index));
  }
  return widths;
}

/** 写入各列宽度与表格下限，返回当前档位是否放得下。 */
function applyColumnWidths(
  table: HTMLTableElement,
  heads: readonly HTMLTableCellElement[],
  available: number,
  narrowest: boolean,
): boolean {
  // 下限按 16px 根字号声明，随根字号缩放；定宽列的下限取渲染宽度（含展开控件、操作列按槽数）
  const scale = (Number.parseFloat(getComputedStyle(document.documentElement).fontSize) || 16) / 16;
  const isFlexible = (cell: HTMLTableCellElement) =>
    cell.dataset['columnMin'] !== undefined || !cell.dataset['columnType'];
  // 先撤掉上一轮写入的列宽：所有列都有宽度而总和小于表宽时，浏览器会把差额按比例摊给各列，量到的就不是声明宽度
  for (const cell of heads) cell.style.removeProperty('--column-flex-width');
  table.style.removeProperty('--table-min-width');
  const shares = heads.map((cell): ColumnShare => {
    const preset = COLUMN_PRESETS[cell.dataset['columnType'] as TableColumnType] as
      ColumnPreset | undefined;
    const min = isFlexible(cell)
      ? (Number(cell.dataset['columnMin']) || UNDECLARED_MIN) * scale
      : cell.getBoundingClientRect().width;
    return {
      min,
      grow: preset?.grow ?? 2,
      max: preset?.maxSize ? Math.max(min, preset.maxSize * scale) : Infinity,
    };
  });
  const required = shares.reduce((sum, share) => sum + share.min, 0);
  setProperty(table, '--table-min-width', narrowest ? '' : `${Math.ceil(required)}px`);
  const layout = Math.max(available, narrowest ? 0 : required);
  let widths: number[];
  if (layout >= required) {
    widths = growColumns(shares, layout);
  } else {
    // 最窄档放不下：定宽列保持下限，弹性列按下限比例压缩
    const fixed = shares.reduce((sum, share, i) => sum + (isFlexible(heads[i]) ? 0 : share.min), 0);
    const flexible = shares.filter((_, i) => isFlexible(heads[i])).map((share) => share.min);
    const squeezed = splitSpareWidth(flexible, Math.max(0, layout - fixed));
    widths = shares.map((share, i) => (isFlexible(heads[i]) ? squeezed.shift()! : share.min));
  }
  heads.forEach((cell, index) => {
    if (shares[index].grow > 0 || isFlexible(cell)) {
      setProperty(cell, '--column-flex-width', `${((widths[index] / layout) * 100).toFixed(4)}%`);
    }
  });
  return available >= required - 0.5;
}

function setProperty(element: HTMLElement, name: string, value: string): void {
  if (element.style.getPropertyValue(name) !== value) {
    element.style.setProperty(name, value);
  }
}

function sameBasis(a: FitBasis, b: FitBasis): boolean {
  return a.width === b.width && a.ceiling === b.ceiling;
}

function narrower(a: TableViewport, b: TableViewport): TableViewport {
  return LEVELS.indexOf(a) >= LEVELS.indexOf(b) ? a : b;
}
