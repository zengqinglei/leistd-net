import { NgTemplateOutlet } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  inject,
  input,
  output,
  viewChild,
} from '@angular/core';
//#if (IncludeLocalization)
import { TranslocoDirective } from '@jsverse/transloco';
//#endif
import { provideIcons } from '@ng-icons/core';
import { lucideInbox, lucideRotateCw } from '@ng-icons/lucide';
import { HlmTableImports } from '@spartan-ng/helm/table';
import { HlmTooltipImports } from '@spartan-ng/helm/tooltip';
import { ColumnDef, PaginationState } from '@tanstack/angular-table';

import { TableLoadError } from '../../../../../../core/components/table-load-error/table-load-error';
import { AccountPreferencesService } from '../../../../../../core/services/account-preferences-service';
import { ListEmpty } from '../../../../../../shared/components/list-empty/list-empty';
import {
  type RowAction,
  RowActions,
} from '../../../../../../shared/components/row-actions/row-actions';
import { StatusBadge } from '../../../../../../shared/components/status-badge/status-badge';
import {
  TableLoading,
  TableLoadingBody,
} from '../../../../../../shared/components/table-loading/table-loading';
import { TablePaginator } from '../../../../../../shared/components/table-paginator/table-paginator';
import { TableColumnImports } from '../../../../../../shared/directives/table-column';
import { TableFit } from '../../../../../../shared/directives/table-fit';
import { TruncatedTooltip } from '../../../../../../shared/directives/truncated-tooltip';
import { AppDate, formatAppDate } from '../../../../../../shared/pipes/app-date-pipe';
import { AppNumber } from '../../../../../../shared/pipes/app-number-pipe';
//#if (!IncludeLocalization)
import { englishText } from '../../../../../../shared/utils/english-text';
//#endif
import {
  columnType,
  tableColumnVisibility,
} from '../../../../../../shared/utils/table-column-meta';
import {
  injectAppTable,
  type AppTableFeatures,
} from '../../../../../../shared/utils/table-features';
import { resolveTableUpdater } from '../../../../../../shared/utils/table-query-state';
import { tableViewportSignal } from '../../../../../../shared/utils/table-viewport';
import { WebhookDeliveryOutputDto } from '../../../../dtos/webhook.dto';
import { DELIVERY_STATUS_KEYS, DELIVERY_STATUS_TONES } from '../../webhook-display';

/**
 * 投递日志表：事件类型与 id、订阅、状态、尝试次数、最近状态码、下次重试、发生时间与重发。
 * 不做行展开：点事件类型打开右侧投递详情抽屉，抽屉顶部列全各列。重发只对终态开放。
 */
@Component({
  selector: 'app-webhook-delivery-table',
  imports: [
    ListEmpty,
    RowActions,
    NgTemplateOutlet,
    TableFit,
    ...TableColumnImports,
    TableLoadError,
    TableLoading,
    TableLoadingBody,
    AppDate,
    AppNumber,
    StatusBadge,
    TablePaginator,
    ...HlmTableImports,
    ...HlmTooltipImports,
    TruncatedTooltip,
    //#if (IncludeLocalization)
    TranslocoDirective,
    //#endif
  ],
  providers: [
    provideIcons({
      lucideInbox,
      lucideRotateCw,
    }),
  ],
  templateUrl: './webhook-delivery-table.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class WebhookDeliveryTable {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly accountPreferences = inject(AccountPreferencesService);
  protected readonly displayTimeZone = this.accountPreferences.timeZone;
  protected readonly displayLocale = this.accountPreferences.displayLocale;
  //#if (!IncludeLocalization)
  protected readonly t = englishText(ENGLISH);
  //#endif

  readonly deliveries = input<WebhookDeliveryOutputDto[]>([]);
  readonly totalCount = input(0);
  readonly pagination = input<PaginationState>({ pageIndex: 0, pageSize: 20 });
  readonly loading = input(false);
  readonly filtered = input(false);
  /** 筛选无匹配时的「清除筛选」：由所属页面或面板清空本列表的全部筛选与搜索。 */
  readonly clearFilters = output<void>();
  readonly loadError = input<string | null>(null);
  readonly canManage = input(false);
  /** 抽屉里打开的投递：该行高亮。 */
  readonly selectedId = input<string | null>(null);
  readonly retryingId = input<string | null>(null);

  readonly reload = output<void>();
  readonly paginationChange = output<PaginationState>();
  readonly open = output<string>();
  readonly retry = output<WebhookDeliveryOutputDto>();

  protected readonly tableViewport = tableViewportSignal();
  private readonly tableFit = viewChild(TableFit);
  protected readonly foldLevel = computed(() => this.tableFit()?.level() ?? this.tableViewport());

  protected readonly columns: ColumnDef<AppTableFeatures, WebhookDeliveryOutputDto>[] = [
    {
      accessorKey: 'eventType',
      id: 'event',
      enableSorting: false,
      ...columnType('title'),
    },
    {
      accessorKey: 'subscriptionName',
      id: 'subscription',
      enableSorting: false,
      ...columnType('text', { priority: 'secondary' }),
    },
    {
      accessorKey: 'status',
      id: 'status',
      enableSorting: false,
      enableHiding: false,
      ...columnType('status', { priority: 'primary', locked: true }),
    },
    {
      accessorKey: 'attemptCount',
      id: 'attempts',
      enableSorting: false,
      ...columnType('count', { priority: 'tertiary' }),
    },
    {
      accessorKey: 'lastStatusCode',
      id: 'lastStatusCode',
      enableSorting: false,
      ...columnType('count', { priority: 'tertiary' }),
    },
    {
      accessorKey: 'nextAttemptAt',
      id: 'nextAttemptAt',
      enableSorting: false,
      ...columnType('datetime', { priority: 'tertiary' }),
    },
    {
      accessorKey: 'creationTime',
      id: 'creationTime',
      enableSorting: false,
      ...columnType('datetime', { priority: 'secondary' }),
    },
    {
      id: 'actions',
      enableSorting: false,
      enableHiding: false,
      ...columnType('actions', { slots: 1 }),
    },
  ];

  private readonly columnVisibility = computed(() => ({
    ...tableColumnVisibility(this.columns, this.foldLevel()),
    actions: this.canManage(),
  }));

  protected readonly columnLabelKeys: Readonly<Record<string, string>> = {
    event: 'webhooks.deliveries.colEvent',
    subscription: 'webhooks.deliveries.colSubscription',
    status: 'webhooks.deliveries.colStatus',
    attempts: 'webhooks.deliveries.colAttempts',
    lastStatusCode: 'webhooks.deliveries.colLastStatusCode',
    nextAttemptAt: 'webhooks.deliveries.colNextAttempt',
    creationTime: 'webhooks.deliveries.colOccurredAt',
  };

  protected readonly statusKeys = DELIVERY_STATUS_KEYS;
  protected readonly statusTones = DELIVERY_STATUS_TONES;

  protected failureReason(
    delivery: WebhookDeliveryOutputDto,
    t: (key: string, params: Record<string, unknown>) => string,
  ): string | null {
    if (delivery.status !== 'failed') return null;
    if (delivery.lastError) return delivery.lastError;
    return delivery.lastStatusCode == null
      ? null
      : t('webhooks.deliveries.httpFailure', { statusCode: delivery.lastStatusCode });
  }

  protected readonly table = injectAppTable(() => ({
    data: this.deliveries(),
    columns: this.columns,
    getRowId: (row) => row.id,
    manualPagination: true,
    rowCount: this.totalCount(),
    onPaginationChange: (updater) =>
      this.paginationChange.emit(resolveTableUpdater(updater, this.pagination())),
    state: {
      columnVisibility: this.columnVisibility(),
      pagination: this.pagination(),
    },
  }));

  readonly currentPage = computed(() => this.pagination().pageIndex + 1);
  readonly totalPages = computed(() => Math.max(1, this.table.getPageCount()));

  changePageSize(pageSize: number): void {
    this.paginationChange.emit({ pageIndex: 0, pageSize });
  }

  /** 聚焦该投递行的事件类型（关闭详情抽屉后回焦）；行不在当前页时返回 `false`。 */
  focusDetails(id: string): boolean {
    const row = Array.from(
      this.host.nativeElement.querySelectorAll<HTMLElement>('[data-testid="webhook-delivery-row"]'),
    ).find((element) => element.dataset['deliveryId'] === id);
    const link = row?.querySelector<HTMLElement>('[data-testid="webhook-delivery-open"]');
    link?.focus();
    return !!link;
  }

  protected rowActions(
    delivery: WebhookDeliveryOutputDto,
    t: (key: string, params?: Record<string, unknown>) => string,
  ): RowAction[] {
    if (!this.canManage()) return [];
    return [
      {
        id: 'retry',
        label: t('webhooks.action.retry'),
        icon: 'lucideRotateCw',
        disabled: this.retryingId() !== null,
        disabledReason:
          delivery.status === 'pending'
            ? t('webhooks.action.retryPending', {
                time: formatAppDate(
                  delivery.nextAttemptAt,
                  'full',
                  this.displayTimeZone(),
                  this.displayLocale(),
                ),
              })
            : null,
        busy: this.retryingId() === delivery.id,
        run: () => this.retry.emit(delivery),
      },
    ];
  }
}
//#if (!IncludeLocalization)

/** 不含本地化时的界面文案，与 `en.json` 同步。 */
const ENGLISH: Record<string, string> = {
  'common.actions': 'Actions',
  'common.pageOf': 'Page {{page}} of {{total}}',
  'common.pagination.first': 'First page',
  'common.pagination.last': 'Last page',
  'common.pagination.next': 'Next page',
  'common.pagination.previous': 'Previous page',
  'common.rowsPerPage': 'Items per page',
  'webhooks.action.retry': 'Resend',
  'webhooks.action.retryPending': 'Still retrying; next attempt at {{time}}',
  'webhooks.deliveries.colAttempts': 'Attempts',
  'webhooks.deliveries.colEvent': 'Event',
  'webhooks.deliveries.colLastStatusCode': 'Last status',
  'webhooks.deliveries.colNextAttempt': 'Next retry',
  'webhooks.deliveries.colOccurredAt': 'Occurred at',
  'webhooks.deliveries.colStatus': 'Status',
  'webhooks.deliveries.colSubscription': 'Subscription',
  'webhooks.deliveries.emptyHint': 'Deliveries appear here once events are published',
  'webhooks.deliveries.emptyTitle': 'No deliveries yet',
  'webhooks.deliveries.httpFailure': 'The endpoint returned HTTP {{statusCode}}',
  'webhooks.deliveries.noResponse': 'No response',
  'webhooks.deliveryStatus.failed': 'Failed',
  'webhooks.deliveryStatus.pending': 'Retrying',
  'webhooks.deliveryStatus.succeeded': 'Succeeded',
  'webhooks.table.currentPageReport': '{{total}} total',
};
//#endif
