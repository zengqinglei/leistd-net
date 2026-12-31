import { ColumnDef } from '@tanstack/angular-table';

import {
  columnType,
  EXPANDER_SIZE,
  isFlexibleColumn,
  LEADING_SIZE,
  tableColumnVisibility,
} from './table-column-meta';

import type { AppTableFeatures } from './table-features';

interface TestRow {
  id: string;
  summary: string;
  detail: string;
  actions: string;
}

describe('tableColumnVisibility', () => {
  const columns: ColumnDef<AppTableFeatures, TestRow>[] = [
    { accessorKey: 'id', id: 'id', meta: { priority: 'primary' } },
    { accessorKey: 'summary', id: 'summary', meta: { priority: 'secondary' } },
    { accessorKey: 'detail', id: 'detail', meta: { priority: 'tertiary' } },
    {
      accessorKey: 'actions',
      id: 'actions',
      meta: { priority: 'tertiary', locked: true },
    },
  ];

  it('shows primary and locked columns on mobile', () => {
    expect(tableColumnVisibility(columns, 'mobile')).toEqual({
      id: true,
      summary: false,
      detail: false,
      actions: true,
    });
  });

  it('adds secondary columns on tablet', () => {
    expect(tableColumnVisibility(columns, 'tablet')).toEqual({
      id: true,
      summary: true,
      detail: false,
      actions: true,
    });
  });

  it('shows all columns on desktop', () => {
    expect(tableColumnVisibility(columns, 'desktop')).toEqual({
      id: true,
      summary: true,
      detail: true,
      actions: true,
    });
  });
});

describe('columnType', () => {
  it('gives fixed columns a size equal to their floor and the preset alignment', () => {
    expect(columnType('amount', { priority: 'tertiary', detail: true })).toEqual({
      size: 128,
      minSize: 128,
      meta: {
        priority: 'tertiary',
        detail: true,
        type: 'amount',
        align: 'end',
        numeric: true,
      },
    });
  });

  it('lets grouped figures share the spare width, right-aligned, with an adjustable floor', () => {
    const quota = { ...columnType('figure', { detail: true }), minSize: 192 };
    expect(isFlexibleColumn('figure')).toBe(true);
    expect(quota).toMatchObject({ minSize: 192, meta: { align: 'end', numeric: true } });
  });

  it('defaults data columns to secondary and keeps the title, control and actions columns shown', () => {
    expect(columnType('status').meta.priority).toBe('secondary');
    for (const type of ['title', 'control', 'actions'] as const) {
      expect(columnType(type, { priority: 'tertiary' }).meta).toMatchObject({
        priority: 'primary',
        locked: true,
      });
    }
  });

  it('adds the expander width to a fixed column and keeps it shown', () => {
    const { size, minSize, meta } = columnType('datetime', {
      priority: 'tertiary',
      expander: true,
    });
    expect(size).toBe(176 + EXPANDER_SIZE);
    expect(minSize).toBe(176 + EXPANDER_SIZE);
    expect(meta).toMatchObject({ priority: 'primary', locked: true, expander: true });
  });

  it('leaves the floor of a flexible column alone when it holds the expander', () => {
    expect(columnType('title', { expander: true }).minSize).toBe(144);
  });

  // 行首图标不隐藏，必须算进下限：弹性主列与定宽列都加
  it('adds the width of a leading image to the floor', () => {
    expect(columnType('title', { leading: true }).minSize).toBe(144 + LEADING_SIZE);
    const { size, minSize } = columnType('code', { leading: true, expander: true });
    expect(size).toBe(120 + EXPANDER_SIZE + LEADING_SIZE);
    expect(minSize).toBe(size);
  });

  it('pins the actions column to the end with its slot count', () => {
    expect(columnType('actions', { slots: 3 }).meta).toMatchObject({
      type: 'actions',
      align: 'end',
      slots: 3,
      headClass: expect.stringContaining('sticky'),
      cellClass: expect.stringContaining('sticky'),
    });
  });
});
