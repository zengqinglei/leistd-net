import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  effect,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Params, Router } from '@angular/router';
//#if (IncludeLocalization)
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
//#endif
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideChevronDown,
  lucideHandshake,
  lucidePlus,
  lucideRefreshCw,
  lucideSearch,
  lucideServer,
} from '@ng-icons/lucide';
import { toast } from '@spartan-ng/brain/sonner';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import {
  HlmInputGroup,
  HlmInputGroupAddon,
  HlmInputGroupInput,
} from '@spartan-ng/helm/input-group';
import { HlmSpinner } from '@spartan-ng/helm/spinner';
import { HlmTooltipImports } from '@spartan-ng/helm/tooltip';
import { defer, EMPTY, firstValueFrom, forkJoin, Subject, tap } from 'rxjs';
import { catchError, debounceTime, finalize, map, startWith, switchMap } from 'rxjs/operators';

import {
  ReauthenticateDialog,
  ReauthenticationProof,
} from '../../../../../../core/components/reauthenticate-dialog/reauthenticate-dialog';
import { injectReauthentication } from '../../../../../../core/components/reauthenticate-dialog/reauthentication';
import { applicationErrorMessage } from '../../../../../../core/errors/application-http-error';
import { ConfirmService } from '../../../../../../core/feedback/confirm-service';
import { FacetedFilter } from '../../../../../../shared/components/faceted-filter/faceted-filter';
//#if (!IncludeLocalization)
import { englishText } from '../../../../../../shared/utils/english-text';
//#endif
import { keywordMatchesQuery } from '../../../../../../shared/utils/table-query-state';
import {
  CreateServiceClientInputDto,
  ReauthenticationProofInputDto,
  ServiceApiOutputDto,
  ServiceClientKind,
  ServiceClientOutputDto,
  UpdateServiceClientInputDto,
} from '../../../../dtos/open-application.dto';
import { OpenApplicationService } from '../../../../services/open-application-service';
import { SecretRevealDialog, SecretRevealKind } from '../secret-reveal-dialog/secret-reveal-dialog';
import { ServiceClientEditDialog } from '../service-client-edit-dialog/service-client-edit-dialog';
import { ServiceClientTable } from '../service-client-table/service-client-table';

/** 再认证证明按本接口的字段名带上；首次提交不带，序列化后是 `{}`。 */
function proofFields(proof?: ReauthenticationProof): ReauthenticationProofInputDto {
  return {
    currentPassword: proof?.password,
    twoFactorCode: proof?.twoFactorCode,
    passkey: proof?.passkey,
  };
}

/**
 * 机器客户端页签：列表全量取回、按名称或 Client ID 与类别在页面上过滤（条件记在 URL 里）；
 * 写操作都经确认身份，会话不够新时弹出对话框后带证明重试。新建与重置后的密钥只显示一次。
 */
@Component({
  selector: 'app-service-clients-panel',
  imports: [
    NgIcon,
    HlmButton,
    HlmSpinner,
    HlmInputGroup,
    HlmInputGroupInput,
    HlmInputGroupAddon,
    ...HlmDropdownMenuImports,
    ...HlmTooltipImports,
    FacetedFilter,
    //#if (IncludeLocalization)
    TranslocoDirective,
    //#endif
    ServiceClientTable,
    ServiceClientEditDialog,
    SecretRevealDialog,
    ReauthenticateDialog,
  ],
  providers: [
    provideIcons({
      lucideChevronDown,
      lucideHandshake,
      lucidePlus,
      lucideRefreshCw,
      lucideSearch,
      lucideServer,
    }),
  ],
  host: { class: 'flex flex-col gap-6' },
  templateUrl: './service-clients-panel.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ServiceClientsPanel {
  private readonly service = inject(OpenApplicationService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly confirmService = inject(ConfirmService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  //#if (IncludeLocalization)
  private readonly transloco = inject(TranslocoService);
  //#else
  protected readonly t = englishText(ENGLISH);
  //#endif
  protected readonly reauth = injectReauthentication();

  private readonly searchSubject = new Subject<string>();
  private readonly refreshRequests = new Subject<void>();
  private readonly queryParams = toSignal(this.route.queryParamMap, {
    initialValue: this.route.snapshot.queryParamMap,
  });

  readonly clients = signal<ServiceClientOutputDto[]>([]);
  /** 授权勾选用的服务 API 目录，与列表一起取。 */
  readonly apis = signal<ServiceApiOutputDto[]>([]);
  readonly loading = signal(false);
  readonly loadError = signal<string | null>(null);

  readonly searchQuery = signal(this.route.snapshot.queryParamMap.get('keyword') ?? '');
  readonly selectedKind = computed<ServiceClientKind | null>(() => {
    const kind = this.queryParams().get('kind');
    return kind === 'internal' || kind === 'partner' ? kind : null;
  });
  readonly hasActiveFilters = computed(
    () => this.searchQuery().trim().length > 0 || this.selectedKind() !== null,
  );
  readonly rows = computed(() => {
    const keyword = this.searchQuery().trim().toLowerCase();
    const kind = this.selectedKind();
    return this.clients().filter(
      (client) =>
        (!kind || client.kind === kind) &&
        (!keyword ||
          client.clientId.toLowerCase().includes(keyword) ||
          (client.displayName ?? '').toLowerCase().includes(keyword)),
    );
  });

  readonly editDialogVisible = signal(false);
  readonly editingClient = signal<ServiceClientOutputDto | null>(null);
  readonly createKind = signal<ServiceClientKind>('internal');

  readonly secretDialogVisible = signal(false);
  readonly secretValue = signal('');
  readonly secretKind = signal<SecretRevealKind>('created');
  readonly secretClient = signal<{ clientId: string; displayName?: string } | null>(null);
  // 仅防确认流程重入
  private readonly busyId = signal<string | null>(null);

  constructor() {
    this.searchSubject
      .pipe(debounceTime(300), takeUntilDestroyed(this.destroyRef))
      .subscribe((keyword) => {
        if (!keywordMatchesQuery(keyword, this.route.snapshot.queryParamMap)) {
          this.updateQuery({ keyword: keyword.trim() || null }, true);
        }
      });
    effect(() => this.searchQuery.set(this.queryParams().get('keyword') ?? ''));

    this.refreshRequests
      .pipe(
        startWith(undefined),
        switchMap(() =>
          defer(() => {
            this.loading.set(true);
            return forkJoin([this.service.getServiceClients(), this.service.getServiceApis()]).pipe(
              catchError((error: unknown) => {
                if (this.clients().length > 0) {
                  this.showRequestError(error);
                } else {
                  this.loadError.set(applicationErrorMessage(error));
                }
                return EMPTY;
              }),
              finalize(() => this.loading.set(false)),
            );
          }),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(([clients, apis]) => {
        this.loadError.set(null);
        this.clients.set(clients);
        this.apis.set(apis);
      });
  }

  onSearchQueryChange(value: string): void {
    this.searchQuery.set(value);
    this.searchSubject.next(value);
  }

  onKindChange(value: ServiceClientKind | null | undefined): void {
    this.updateQuery({ kind: value ?? null });
  }

  reloadList(): void {
    this.refreshRequests.next();
  }

  openCreateDialog(kind: ServiceClientKind): void {
    this.createKind.set(kind);
    this.editingClient.set(null);
    this.editDialogVisible.set(true);
  }

  openEditDialog(client: ServiceClientOutputDto): void {
    this.editingClient.set(client);
    this.editDialogVisible.set(true);
  }

  readonly handleSave = (data: CreateServiceClientInputDto | UpdateServiceClientInputDto) => {
    const editing = this.editingClient();
    return this.reauth
      .execute((proof) =>
        editing
          ? this.service.updateServiceClient(editing.id, { ...data, ...proofFields(proof) })
          : this.service.createServiceClient({
              ...(data as CreateServiceClientInputDto),
              ...proofFields(proof),
            }),
      )
      .pipe(
        tap((result) => {
          this.reauth.complete();
          this.notifySuccess(
            editing ? 'openApp.serviceClient.toast.updated' : 'openApp.serviceClient.toast.created',
          );
          this.editDialogVisible.set(false);
          if (result.clientSecret) {
            this.showSecret(result, result.clientSecret, 'created');
          }
          this.reloadList();
        }),
      );
  };

  async handleResetSecret(client: ServiceClientOutputDto): Promise<void> {
    if (this.busyId() !== null) return;
    this.busyId.set(client.id);
    try {
      const confirmed = await this.confirmService.open({
        //#if (IncludeLocalization)
        message: this.transloco.translate('openApp.serviceClient.confirm.resetSecretMessage', {
          name: client.displayName || client.clientId,
        }),
        header: this.transloco.translate('openApp.confirm.resetSecretHeader'),
        confirmText: this.transloco.translate('common.ok'),
        cancelText: this.transloco.translate('common.cancel'),
        //#else
        message: `Reset the secret of ${client.displayName || client.clientId}? The old secret stops working immediately.`,
        header: 'Confirm secret reset',
        //#endif
        variant: 'destructive',
      });
      if (!confirmed) return;

      const result = await firstValueFrom(
        this.reauth.execute((proof) =>
          this.service.resetServiceClientSecret(client.id, proofFields(proof)),
        ),
        { defaultValue: undefined },
      );
      if (!result) return;
      this.reauth.complete();
      this.showSecret(client, result.clientSecret, 'reset');
      this.reloadList();
    } catch (error: unknown) {
      this.showRequestError(error);
    } finally {
      this.busyId.set(null);
    }
  }

  async handleDelete(client: ServiceClientOutputDto): Promise<void> {
    if (this.busyId() !== null) return;
    this.busyId.set(client.id);
    try {
      const confirmed = await this.confirmService.open({
        //#if (IncludeLocalization)
        message: this.transloco.translate('openApp.serviceClient.confirm.deleteMessage', {
          name: client.displayName || client.clientId,
        }),
        header: this.transloco.translate('openApp.confirm.deleteHeader'),
        confirmText: this.transloco.translate('common.ok'),
        cancelText: this.transloco.translate('common.cancel'),
        //#else
        message: `Delete machine client ${client.displayName || client.clientId}? Services using this Client ID will no longer get tokens.`,
        header: 'Confirm deletion',
        //#endif
        variant: 'destructive',
      });
      if (!confirmed) return;

      const deleted = await firstValueFrom(
        this.reauth.execute((proof) =>
          this.service.deleteServiceClient(client.id, proofFields(proof)).pipe(map(() => true)),
        ),
        { defaultValue: false },
      );
      if (!deleted) return;
      this.reauth.complete();
      this.notifySuccess('openApp.serviceClient.toast.deleted');
      this.reloadList();
    } catch (error: unknown) {
      // 仍是某些服务 API 的所属客户端时，服务端把 API 名单写在错误说明里
      this.showRequestError(error);
    } finally {
      this.busyId.set(null);
    }
  }

  onSecretDialogVisibleChange(visible: boolean): void {
    if (!visible) {
      this.secretValue.set('');
      this.secretClient.set(null);
    }
    this.secretDialogVisible.set(visible);
  }

  private showSecret(
    client: Pick<ServiceClientOutputDto, 'clientId' | 'displayName'>,
    secret: string,
    kind: SecretRevealKind,
  ): void {
    this.secretValue.set(secret);
    this.secretKind.set(kind);
    this.secretClient.set({
      clientId: client.clientId,
      displayName: client.displayName ?? undefined,
    });
    this.secretDialogVisible.set(true);
  }

  private updateQuery(queryParams: Params, replaceUrl = false): void {
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams,
      queryParamsHandling: 'merge',
      replaceUrl,
    });
  }

  //#if (IncludeLocalization)
  private notifySuccess(key: string): void {
    toast.success(this.transloco.translate('common.success'), {
      description: this.transloco.translate(key),
    });
  }

  private showRequestError(error: unknown): void {
    toast.error(this.transloco.translate('common.requestError'), {
      description: applicationErrorMessage(error),
    });
  }
  //#else
  private notifySuccess(key: string): void {
    toast.success('Success', { description: this.t(key) });
  }

  private showRequestError(error: unknown): void {
    toast.error('Request failed', { description: applicationErrorMessage(error) });
  }
  //#endif
}
//#if (!IncludeLocalization)

/** 不含本地化时的界面文案，与 `en.json` 同步。 */
const ENGLISH: Record<string, string> = {
  'common.clearFilter': 'Clear filter',
  'common.noResults': 'No results',
  'common.refresh': 'Refresh',
  'openApp.serviceClient.searchPlaceholder': 'Search by name / Client ID...',
  'openApp.serviceClient.kindLabel': 'Kind',
  'openApp.serviceClient.kind.internal': 'Internal service',
  'openApp.serviceClient.kind.partner': 'External partner',
  'openApp.serviceClient.create': 'New machine client',
  'openApp.serviceClient.toast.created': 'Machine client created',
  'openApp.serviceClient.toast.updated': 'Machine client updated',
  'openApp.serviceClient.toast.deleted': 'Machine client deleted',
  'openApp.reauth.serviceClient': 'Changing machine clients needs you to confirm it is you.',
};
//#endif
