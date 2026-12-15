import { ChangeDetectionStrategy, Component, computed, signal, viewChild } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { TableViewport } from '../utils/table-column-meta';
import { TableColumnImports } from './table-column';
import { growColumns, splitSpareWidth, TableFit } from './table-fit';

import type { TableColumnType } from '../utils/table-features';

/**
 * 每档显示的列：模拟优先级折叠。下限之和 desktop 892px（180+200+128+112+96+176）、tablet 620px。
 * `extra` 模拟由外部加入的勾选列（48px）。
 */
const COLUMNS: Record<TableViewport, TableColumnType[]> = {
  desktop: ['title', 'summary', 'date', 'status', 'count', 'datetime'],
  tablet: ['title', 'summary', 'date', 'status'],
  mobile: ['title', 'status'],
};

@Component({
  imports: [TableFit, TableColumnImports],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div [appTableFit]="ceiling()" [style.width.px]="width()">
      @defer (when shown()) {
        <div style="overflow-x: auto">
          <table style="width: 100%; border-collapse: collapse">
            <thead>
              <tr>
                @for (type of columns(); track $index) {
                  <th [appColumn]="type">{{ text() }}</th>
                }
              </tr>
            </thead>
            <tbody>
              <tr>
                @for (type of columns(); track $index) {
                  <td [appColumn]="type">{{ text() }}</td>
                }
              </tr>
            </tbody>
          </table>
        </div>
      }
    </div>
  `,
})
class Host {
  readonly ceiling = signal<TableViewport>('desktop');
  readonly width = signal(1400);
  readonly shown = signal(true);
  readonly extra = signal(false);
  readonly text = signal('x');
  readonly fit = viewChild.required(TableFit);
  readonly columns = computed<TableColumnType[]>(() => [
    ...(this.extra() ? (['control'] as const) : []),
    ...COLUMNS[this.fit().level()],
  ]);
}

/**
 * 真实布局下的列宽与折叠档位：Vitest 浏览器模式有真实的 ResizeObserver、排版与全局样式。
 */
describe('TableFit', () => {
  async function settle(): Promise<void> {
    for (let frame = 0; frame < 3; frame++) {
      await new Promise<void>((resolve) => requestAnimationFrame(() => resolve()));
    }
  }

  function create(setup: (host: Host) => void = () => undefined): {
    host: Host;
    widths: () => number[];
  } {
    const fixture = TestBed.createComponent(Host);
    setup(fixture.componentInstance);
    fixture.autoDetectChanges();
    const element = fixture.nativeElement as HTMLElement;
    return {
      host: fixture.componentInstance,
      widths: () =>
        [...element.querySelectorAll('th')].map((cell) =>
          Math.round(cell.getBoundingClientRect().width),
        ),
    };
  }

  it('spreads the spare width by type weight and caps the main columns', async () => {
    const { host, widths } = create();
    for (const [width, expected] of [
      [1400, [332, 352, 179, 163, 147, 227]],
      [1920, [480, 480, 240, 224, 208, 288]],
      [900, [182, 202, 129, 113, 97, 177]],
    ] as const) {
      host.width.set(width);
      await expect.poll(() => widths()).toEqual(expected);
    }
  });

  it('folds down a level at a time once the column floors no longer fit', async () => {
    const { host, widths } = create();
    await expect.poll(() => host.fit().level()).toBe('desktop');
    host.width.set(800);
    await expect.poll(() => host.fit().level()).toBe('tablet');
    await expect.poll(() => widths()).toEqual([248, 268, 151, 135]);
    host.width.set(500);
    await expect.poll(() => host.fit().level()).toBe('mobile');
  });

  it('lets the narrowest level shrink the flexible columns to the container', async () => {
    const { host, widths } = create((h) => h.width.set(250));
    await expect.poll(() => host.fit().level()).toBe('mobile');
    await expect.poll(() => widths()).toEqual([138, 112]);
  });

  it('restores the wider level once the container grows again', async () => {
    const { host } = create();
    await settle();
    host.width.set(800);
    await expect.poll(() => host.fit().level()).toBe('tablet');
    host.width.set(1400);
    await expect.poll(() => host.fit().level()).toBe('desktop');
  });

  it('never goes wider than the viewport ceiling', async () => {
    const { host } = create((h) => h.ceiling.set('mobile'));
    await expect.poll(() => host.fit().level()).toBe('mobile');
  });

  it('measures a table that appears after the container was observed', async () => {
    const { host } = create((h) => {
      h.shown.set(false);
      h.width.set(800);
    });
    await settle();
    host.shown.set(true);
    await expect.poll(() => host.fit().level()).toBe('tablet');
  });

  it('judges again when a column is added from outside at the same level', async () => {
    const { host } = create((h) => h.width.set(900));
    await expect.poll(() => host.fit().level()).toBe('desktop');
    host.extra.set(true);
    await expect.poll(() => host.fit().level()).toBe('tablet');
    host.extra.set(false);
    await expect.poll(() => host.fit().level()).toBe('desktop');
  });

  it('does not depend on the cell text', async () => {
    const { host } = create((h) => h.width.set(900));
    await expect.poll(() => host.fit().level()).toBe('desktop');
    host.text.set('a very long label '.repeat(20));
    await settle();
    expect(host.fit().level()).toBe('desktop');
  });
});

describe('splitSpareWidth', () => {
  it('splits evenly when every share clears its floor', () => {
    expect(splitSpareWidth([180, 200], 600)).toEqual([300, 300]);
  });

  it('gives a column its floor first when the even share falls below it', () => {
    expect(splitSpareWidth([180, 96, 96], 450)).toEqual([180, 135, 135]);
  });

  it('shrinks in proportion to the floors when even the floors do not fit', () => {
    expect(splitSpareWidth([200, 100], 150)).toEqual([100, 50]);
  });
});

describe('growColumns', () => {
  const column = (min: number, grow: number, max = Infinity) => ({ min, grow, max });

  it('spreads the spare width by weight on top of the floors', () => {
    expect(growColumns([column(100, 3), column(100, 1)], 400)).toEqual([250, 150]);
  });

  it('hands what a capped column cannot take to the others', () => {
    expect(growColumns([column(100, 3, 200), column(100, 1)], 500)).toEqual([200, 300]);
  });

  it('never grows a zero-weight column', () => {
    expect(growColumns([column(48, 0), column(100, 1)], 300)).toEqual([48, 252]);
  });
});
