import { NgTemplateOutlet } from '@angular/common';
import { Directive, computed, inject, input, output, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
//#if (IncludeLocalization)
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
//#endif
import { provideIcons } from '@ng-icons/core';
import { lucideInbox, lucideRotateCw } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCheckbox } from '@spartan-ng/helm/checkbox';
import { HlmTableImports } from '@spartan-ng/helm/table';
import { HlmTooltipImports } from '@spartan-ng/helm/tooltip';
import { ColumnDef } from '@tanstack/angular-table';
import { interval } from 'rxjs';

import { AccountPreferencesService } from '../../../../../../core/services/account-preferences-service';
import { ListEmpty } from '../../../../../../shared/components/list-empty/list-empty';
import { RelativeTimeLabel } from '../../../../../../shared/components/relative-time-label/relative-time-label';
import {
  type RowAction,
  RowActions,
} from '../../../../../../shared/components/row-actions/row-actions';
import {
  StatusBadge,
  StatusTone,
} from '../../../../../../shared/components/status-badge/status-badge';
import {
  TableLoading,
  TableLoadingBody,
} from '../../../../../../shared/components/table-loading/table-loading';
import { TablePaginator } from '../../../../../../shared/components/table-paginator/table-paginator';
import { TableColumnImports } from '../../../../../../shared/directives/table-column';
import { TableFit } from '../../../../../../shared/directives/table-fit';
import { TruncatedTooltip } from '../../../../../../shared/directives/truncated-tooltip';
import { AppDate } from '../../../../../../shared/pipes/app-date-pipe';
import { AppNumber } from '../../../../../../shared/pipes/app-number-pipe';
//#if (!IncludeLocalization)
import { englishText } from '../../../../../../shared/utils/english-text';
//#endif
import {
  columnType,
  tableColumnVisibility,
} from '../../../../../../shared/utils/table-column-meta';
import {
  AppTableFeatures,
  injectAppTable,
  type TableColumnPriority,
  type TableColumnType,
} from '../../../../../../shared/utils/table-features';
import { tableViewportSignal } from '../../../../../../shared/utils/table-viewport';
import { resolveDisplayTimeZone } from '../../../../../../shared/utils/zoned-time';
import {
  //#if (!IncludeLocalization)
  ENGLISH,
  //#endif
  EventRecord,
  EventRow,
  EventView,
  canRecover,
  canSelect,
  displayState,
  recoveryAction,
  reasonKey,
  stateLabelKey,
  stateTone,
} from '../../distributed-event-display';

export const EVENT_TABLE_IMPORTS = [
  NgTemplateOutlet,
  TableLoading,
  TableLoadingBody,
  HlmBadge,
  HlmButton,
  HlmCheckbox,
  ListEmpty,
  RowActions,
  ...HlmTableImports,
  ...HlmTooltipImports,
  RelativeTimeLabel,
  StatusBadge,
  TablePaginator,
  TableFit,
  ...TableColumnImports,
  TruncatedTooltip,
  AppDate,
  AppNumber,
  //#if (IncludeLocalization)
  TranslocoDirective,
  //#endif
];
export const EVENT_TABLE_ICONS = provideIcons({ lucideInbox, lucideRotateCw });

/** 四张表共用的呈现与选择行为；视图由具体表固定，分页与 URL 由页面编排。 */
@Directive()
export abstract class DistributedEventTable {
  private static sequence = 0;
  protected abstract view(): EventView;
  readonly rows = input<EventRow[]>([]);
  readonly totalCount = input(0);
  readonly page = input(0);
  readonly pageSize = input(10);
  readonly canManage = input(false);
  readonly selected = input<string[]>([]);
  readonly recordId = input<string | null>(null);
  readonly busy = input(false);
  readonly loading = input(false);
  /** 首次加载或换条件后失败的原因；与空态一样放在表体占位格里，表头保持挂载。 */
  readonly loadError = input<string | null>(null);
  /** 当前页签有生效的筛选或搜索：与工具栏「清除筛选」同一判定。 */
  readonly filtered = input(false);
  /** 筛选无匹配时的「清除筛选」：由页面清空当前页签的全部筛选与搜索。 */
  readonly clearFilters = output<void>();
  readonly open = output<string>();
  readonly retry = output<void>();
  readonly recover = output<EventRecord>();
  readonly selectionChange = output<string[]>();
  readonly pageChange = output<number>();
  readonly pageSizeChange = output<number>();
  readonly jumpTo = output<{ view: EventView; status: string; eventName?: string }>();
  private readonly preferences = inject(AccountPreferencesService);
  protected readonly displayTimeZone = this.preferences.timeZone;
  protected readonly displayLocale = this.preferences.displayLocale;
  //#if (IncludeLocalization)
  private readonly transloco = inject(TranslocoService);
  protected readonly t = (key: string, params?: Record<string, unknown>) =>
    this.transloco.translate(key, params);
  //#else
  protected readonly t = englishText(ENGLISH);
  //#endif
  protected readonly now = signal(Date.now());
  protected readonly rowHeight = computed(() => (this.view() === 'catalog' ? 85 : 53));
  protected readonly tableViewport = tableViewportSignal();
  protected readonly relativeTimeZone = computed(() =>
    resolveDisplayTimeZone(this.displayTimeZone()),
  );
  private readonly tableFit = viewChild(TableFit);
  /** 本页可勾选的行；不可勾选的行照样渲染复选框，禁用并说明原因。 */
  protected readonly selectableRows = computed(() =>
    this.rows().filter((row) => row.record && canSelect(row.record)),
  );
  protected readonly allChecked = computed(() => {
    const eligible = this.selectableRows();
    return eligible.length > 0 && eligible.every((row) => this.selected().includes(row.id));
  });
  protected readonly someChecked = computed(
    () =>
      !this.allChecked() && this.selectableRows().some((row) => this.selected().includes(row.id)),
  );
  /** 禁用复选框的原因只有一种，全表共用一个说明元素。 */
  protected readonly selectReasonId = `event-select-reason-${++DistributedEventTable.sequence}`;
  protected abstract columnsForView(): ColumnDef<AppTableFeatures, EventRow>[];
  protected readonly columns = computed(() => this.columnsForView());
  protected dataColumn(
    id: string,
    type: TableColumnType,
    priority: TableColumnPriority = 'tertiary',
  ): ColumnDef<AppTableFeatures, EventRow> {
    return { id, enableSorting: false, ...columnType(type, { priority }) };
  }
  protected selectionColumns(): ColumnDef<AppTableFeatures, EventRow>[] {
    return this.canManage()
      ? [{ id: 'select', enableSorting: false, ...columnType('control') }]
      : [];
  }
  protected titleColumn(): ColumnDef<AppTableFeatures, EventRow> {
    return { id: 'event', enableSorting: false, ...columnType('title') };
  }
  protected statusColumn(): ColumnDef<AppTableFeatures, EventRow> {
    return {
      id: 'status',
      enableSorting: false,
      enableHiding: false,
      ...columnType('status', { priority: 'primary', locked: true }),
    };
  }
  protected actionsColumn(): ColumnDef<AppTableFeatures, EventRow> {
    return {
      id: 'actions',
      enableSorting: false,
      enableHiding: false,
      ...columnType('actions', { slots: 1 }),
    };
  }
  readonly table = injectAppTable(() => ({
    data: this.rows(),
    columns: this.columns(),
    getRowId: (row) => row.id,
    manualPagination: true,
    rowCount: this.totalCount(),
    state: {
      pagination: { pageIndex: this.page(), pageSize: this.pageSize() },
      columnVisibility: {
        ...tableColumnVisibility(this.columns(), this.tableFit()?.level() ?? this.tableViewport()),
        actions: this.hasRowActions(),
      },
    },
  }));

  constructor() {
    interval(60_000)
      .pipe(takeUntilDestroyed())
      .subscribe(() => this.now.set(Date.now()));
  }
  protected lastPage(): number {
    return Math.max(0, Math.ceil(this.totalCount() / this.pageSize()) - 1);
  }
  protected changePage(page: number): void {
    this.pageChange.emit(page);
  }
  protected openRecord(id: string): void {
    this.open.emit(id);
  }
  /** 本页没有可恢复的记录时不显示操作列；没有行（加载中、空表）时按权限定，列不跳动。目录没有行操作。 */
  protected readonly hasRowActions = computed(
    () =>
      this.canManage() &&
      this.view() !== 'catalog' &&
      (!this.rows().length || this.rows().some((row) => row.record && canRecover(row.record))),
  );
  protected rowActions(row: EventRow): RowAction[] {
    const record = row.record;
    if (!this.canManage() || !record || !canRecover(record)) return [];
    return [
      {
        id: 'recover',
        label: this.t(`distributedEvents.action.${this.action()}`),
        icon: 'lucideRotateCw',
        disabled: this.busy(),
        run: () => this.recover.emit(record),
      },
    ];
  }
  protected selectable(record: EventRecord | undefined): boolean {
    return !!record && canSelect(record);
  }
  protected tone(row: EventRow): StatusTone {
    return stateTone(this.view(), displayState(this.view(), row.status, row.attempts));
  }
  protected statusLabel(row: EventRow): string {
    return stateLabelKey(this.view(), displayState(this.view(), row.status, row.attempts));
  }
  protected statusReason(row: EventRow): string | null {
    if (!row.error || row.error === '—') return null;
    if (this.isRejection()) {
      return row.status === 'pending' || row.status === 'redecodePending'
        ? this.reasonLabel(row.error)
        : null;
    }
    return row.status === 'failed' || row.status === 'deadLettered' ? row.error : null;
  }
  protected selectReason(): string {
    return this.t(`distributedEvents.selectDisabled.${this.view()}`);
  }
  protected isRejection(): boolean {
    return this.view() === 'rejections';
  }
  protected action(): string {
    return recoveryAction(this.view());
  }
  protected reasonLabel(reason: string): string {
    const key = reasonKey(reason);
    return key ? this.t(key) : reason;
  }
  protected toggle(id: string, checked: boolean): void {
    this.selectionChange.emit(
      checked
        ? [...new Set([...this.selected(), id])].slice(0, 100)
        : this.selected().filter((value) => value !== id),
    );
  }
  protected toggleAll(checked: boolean): void {
    this.selectionChange.emit(
      checked
        ? this.selectableRows()
            .map((row) => row.id)
            .slice(0, 100)
        : [],
    );
  }
  protected jump(view: EventView, status: string, eventName?: string): void {
    this.jumpTo.emit({ view, status, eventName });
  }
}
