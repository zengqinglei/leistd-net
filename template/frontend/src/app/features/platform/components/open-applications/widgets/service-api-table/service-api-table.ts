import { NgTemplateOutlet } from '@angular/common';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  input,
  output,
  viewChild,
} from '@angular/core';
//#if (IncludeLocalization)
import { TranslocoDirective } from '@jsverse/transloco';
//#endif
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideChevronRight, lucideInbox, lucidePencil } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmTableImports } from '@spartan-ng/helm/table';
import { ColumnDef } from '@tanstack/angular-table';

import { TableLoadError } from '../../../../../../core/components/table-load-error/table-load-error';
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
import { ColumnValue } from '../../../../../../shared/directives/column-value';
import { TableColumnImports } from '../../../../../../shared/directives/table-column';
import { TableFit } from '../../../../../../shared/directives/table-fit';
//#if (!IncludeLocalization)
import { englishText } from '../../../../../../shared/utils/english-text';
//#endif
import {
  columnType,
  hiddenDetailColumns,
  tableColumnVisibility,
} from '../../../../../../shared/utils/table-column-meta';
import {
  injectAppTable,
  type AppTableFeatures,
} from '../../../../../../shared/utils/table-features';
import { tableViewportSignal } from '../../../../../../shared/utils/table-viewport';
import { ServiceApiOutputDto } from '../../../../dtos/open-application.dto';

/** 服务 API 表格：全量展示；只有编辑，没有删除（停用在编辑里），内置 API 只读、不给操作。 */
@Component({
  selector: 'app-service-api-table',
  imports: [
    ListEmpty,
    RowActions,
    StatusBadge,
    NgTemplateOutlet,
    ColumnValue,
    TableFit,
    ...TableColumnImports,
    TableLoadError,
    TableLoading,
    TableLoadingBody,
    NgIcon,
    HlmBadge,
    HlmButton,
    ...HlmTableImports,
    //#if (IncludeLocalization)
    TranslocoDirective,
    //#endif
  ],
  providers: [
    provideIcons({
      lucideChevronRight,
      lucideInbox,
      lucidePencil,
    }),
  ],
  templateUrl: './service-api-table.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ServiceApiTable {
  //#if (!IncludeLocalization)
  protected readonly t = englishText(ENGLISH);
  //#endif
  readonly apis = input<ServiceApiOutputDto[]>([]);
  readonly loading = input(false);
  readonly loadError = input<string | null>(null);
  readonly retry = output<void>();
  readonly edit = output<ServiceApiOutputDto>();

  protected readonly tableViewport = tableViewportSignal();
  private readonly tableFit = viewChild(TableFit);
  protected readonly foldLevel = computed(() => this.tableFit()?.level() ?? this.tableViewport());

  protected readonly columns: ColumnDef<AppTableFeatures, ServiceApiOutputDto>[] = [
    {
      accessorKey: 'name',
      id: 'name',
      enableHiding: false,
      ...columnType('title'),
    },
    {
      accessorKey: 'audience',
      id: 'audience',
      ...columnType('code', { priority: 'secondary', detail: true }),
    },
    {
      accessorKey: 'ownerClientId',
      id: 'owner',
      ...columnType('code', { priority: 'secondary', detail: true }),
    },
    {
      accessorKey: 'external',
      id: 'external',
      ...columnType('status', { priority: 'tertiary', detail: true }),
    },
    {
      accessorKey: 'exchangeTarget',
      id: 'exchangeTarget',
      ...columnType('status', { priority: 'tertiary', detail: true }),
    },
    {
      accessorKey: 'disabled',
      id: 'status',
      enableHiding: false,
      ...columnType('status', { priority: 'primary', locked: true }),
    },
    { id: 'actions', enableHiding: false, ...columnType('actions', { slots: 1 }) },
  ];

  protected readonly columnLabelKeys: Readonly<Record<string, string>> = {
    name: 'openApp.serviceApi.col.name',
    audience: 'openApp.serviceApi.col.audience',
    owner: 'openApp.serviceApi.col.owner',
    external: 'openApp.serviceApi.col.external',
    exchangeTarget: 'openApp.serviceApi.col.exchangeTarget',
    status: 'openApp.serviceApi.col.status',
  };

  readonly hasCollapsedColumns = computed(() => this.foldLevel() !== 'desktop');

  protected readonly table = injectAppTable(() => ({
    data: this.apis(),
    columns: this.columns,
    getRowId: (row) => row.name,
    enableSorting: false,
    state: {
      columnVisibility: {
        ...tableColumnVisibility(this.columns, this.foldLevel()),
        actions: this.hasRowActions(),
      },
    },
  }));

  protected detailColumns() {
    return hiddenDetailColumns(this.table);
  }

  /** 只有内置 API 时没有可用操作，不显示操作列；没有行时保留，列不跳动。 */
  protected readonly hasRowActions = computed(
    () => !this.apis().length || this.apis().some((api) => !api.builtIn),
  );

  /** 内置 API 只读，不给操作。 */
  protected rowActions(api: ServiceApiOutputDto, t: (key: string) => string): RowAction[] {
    return api.builtIn
      ? []
      : [
          {
            id: 'edit',
            label: t('common.edit'),
            icon: 'lucidePencil',
            run: () => this.edit.emit(api),
          },
        ];
  }
}
//#if (!IncludeLocalization)

/** 不含本地化时的界面文案，与 `en.json` 同步。 */
const ENGLISH: Record<string, string> = {
  'common.actions': 'Actions',
  'common.details': 'View details',
  'common.edit': 'Edit',
  'openApp.serviceApi.builtIn': 'Built-in',
  'openApp.serviceApi.col.name': 'API',
  'openApp.serviceApi.col.audience': 'Audience',
  'openApp.serviceApi.col.owner': 'Owner client',
  'openApp.serviceApi.col.external': 'External',
  'openApp.serviceApi.col.exchangeTarget': 'Exchange target',
  'openApp.serviceApi.col.status': 'Status',
  'openApp.serviceApi.yes': 'Yes',
  'openApp.serviceApi.no': 'No',
  'openApp.serviceApi.status.enabled': 'Enabled',
  'openApp.serviceApi.status.disabled': 'Disabled',
  'openApp.serviceApi.emptyTitle': 'No service APIs yet',
  'openApp.serviceApi.emptyHint': 'Register the APIs that machine clients may call',
};
//#endif
