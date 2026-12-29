import {
  viewChild,
  ElementRef,
  computed,
  effect,
  input,
  ChangeDetectionStrategy,
  Component,
  model,
  signal,
} from '@angular/core';
import {
  FormField,
  minLength,
  email as emailValidator,
  form,
  maxLength,
  required,
  validate,
} from '@angular/forms/signals';
//#if (IncludeLocalization)
import { TranslocoDirective } from '@jsverse/transloco';
//#endif
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmSpinner } from '@spartan-ng/helm/spinner';
import { firstValueFrom, Observable } from 'rxjs';

import { DialogClose } from '../../../../../../core/components/dialog-close/dialog-close';
import { API_ERROR_CODES } from '../../../../../../core/errors/api-error-codes';
import { ApplicationHttpError } from '../../../../../../core/errors/application-http-error';
import { injectFormSubmission } from '../../../../../../core/validation/form-submission';
import {
  PASSWORD_MAX_LENGTH,
  PASSWORD_MIN_LENGTH,
} from '../../../../../../core/validation/password-rule';
import { ImeGuard } from '../../../../../../shared/directives/ime-guard';
import { KeepOpenOnHistory } from '../../../../../../shared/directives/keep-open-on-history';
//#if (!IncludeLocalization)
import { englishText } from '../../../../../../shared/utils/english-text';
//#endif
import {
  TENANT_CONNECTION_STRING_MAX_LENGTH,
  TENANT_DEFAULT_CONNECTION_NAME,
} from '../../../../dtos/tenant-connection.dto';
import {
  CreateTenantInputDto,
  TENANT_NAME_MAX_LENGTH,
  TENANT_NAME_PATTERN,
  TenantOutputDto,
  UpdateTenantInputDto,
} from '../../../../dtos/tenant.dto';
import { TenantDomainList } from '../tenant-domain-list/tenant-domain-list';

interface TenantEditFormModel {
  name: string;
  displayName: string;
  description: string;
  adminEmail: string;
  adminPassword: string;
  connectionString: string;
  loginEmailDomains: string[];
  siteHosts: string[];
}

/**
 * 租户新建 / 编辑对话框。新建时提供初始管理员的邮箱与密码，编辑改名称、显示名与描述。
 * 登录邮箱域名与站点域名两组新建、编辑都有，随租户一起整组保存。
 *
 * 分库只在新建时定案：填了连接串就登记到默认名下，后端在播种前完成登记；建好后再分库会被
 * 409 拒绝。详情里的连接列表用于给已分库的租户补登或换连接串。
 */
@Component({
  selector: 'app-tenant-edit-dialog',
  // 两支各写一遍而不是在数组里插条件项：剔掉 TranslocoDirective 之后这一行只有 84 字符，
  // prettier 会要求压成一行，而带上它就超过 100 必须换行——同一份写法满足不了两种取值
  //#if (IncludeLocalization)
  imports: [
    ImeGuard,
    KeepOpenOnHistory,
    DialogClose,
    HlmSpinner,
    FormField,
    HlmButton,
    HlmInput,
    ...HlmDialogImports,
    ...HlmFieldImports,
    TenantDomainList,
    TranslocoDirective,
  ],
  //#else
  imports: [
    ImeGuard,
    KeepOpenOnHistory,
    DialogClose,
    HlmSpinner,
    FormField,
    HlmButton,
    HlmInput,
    ...HlmDialogImports,
    ...HlmFieldImports,
    TenantDomainList,
  ],
  //#endif
  templateUrl: './tenant-edit-dialog.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TenantEditDialog {
  private readonly tenantFormRoot = viewChild.required<ElementRef<HTMLElement>>('tenantFormRoot');
  private readonly submitForm = injectFormSubmission();
  readonly saving = computed(() => this.tenantForm().submitting());
  readonly open = model(false);
  readonly tenant = input<TenantOutputDto | null>(null);
  readonly saveAction =
    input.required<(dto: CreateTenantInputDto | UpdateTenantInputDto) => Observable<unknown>>();
  //#if (!IncludeLocalization)
  protected readonly t = englishText(ENGLISH);
  //#endif

  readonly isEdit = computed(() => this.tenant() !== null);

  /** 编辑时名称与原名逐字相同（不 trim）：视为没改名。 */
  private isUnchangedName(value: string): boolean {
    return this.isEdit() && value === this.tenant()?.name;
  }

  protected readonly formModel = signal<TenantEditFormModel>({
    name: '',
    displayName: '',
    description: '',
    adminEmail: '',
    adminPassword: '',
    connectionString: '',
    loginEmailDomains: [],
    siteHosts: [],
  });

  readonly tenantForm = form(this.formModel, (path) => {
    required(path.name);
    // 编辑时名称原样未改（不 trim 比较）就不按新规则校验、原样送回：存量名称可能早于这条规则（与后端一致）。
    maxLength(path.name, TENANT_NAME_MAX_LENGTH, {
      when: (ctx) => !this.isUnchangedName(ctx.value()),
    });
    // 按提交时的值（去掉首尾空白）校验；空值归 required、超长归 maxLength，这里不重复提示。
    validate(path.name, (ctx) => {
      if (this.isUnchangedName(ctx.value())) {
        return null;
      }
      const name = ctx.value().trim();
      return name && name.length <= TENANT_NAME_MAX_LENGTH && !TENANT_NAME_PATTERN.test(name)
        ? { kind: 'tenantNamePattern' }
        : null;
    });
    maxLength(path.displayName, 128);
    maxLength(path.description, 256);
    // 管理员账号仅在新建模式提供并校验（编辑模式无该字段）。
    required(path.adminEmail, { when: () => !this.isEdit() });
    emailValidator(path.adminEmail, { when: () => !this.isEdit() });
    required(path.adminPassword, { when: () => !this.isEdit() });
    minLength(path.adminPassword, PASSWORD_MIN_LENGTH, { when: () => !this.isEdit() });
    maxLength(path.adminPassword, PASSWORD_MAX_LENGTH, { when: () => !this.isEdit() });
    // 连接串可选，只钉长度上限（常量与详情页的连接编辑器同源）
    maxLength(path.connectionString, TENANT_CONNECTION_STRING_MAX_LENGTH, {
      when: () => !this.isEdit(),
    });
  });

  constructor() {
    effect(() => {
      // 打开时按当前租户重置表单：新建走空白模型，编辑回填既有值。
      if (!this.open()) {
        return;
      }

      const tenant = this.tenant();
      this.tenantForm().reset();
      this.formModel.set({
        name: tenant?.name ?? '',
        displayName: tenant?.displayName ?? '',
        description: tenant?.description ?? '',
        adminEmail: '',
        adminPassword: '',
        // 连接串不留在内存里等下一次打开：它和口令同级
        connectionString: '',
        loginEmailDomains: [...(tenant?.loginEmailDomains ?? [])],
        siteHosts: [...(tenant?.siteHosts ?? [])],
      });
    });
  }

  async onSubmit(): Promise<void> {
    this.formModel.update((value) => ({
      ...value,
      name: this.isUnchangedName(value.name) ? value.name : value.name.trim(),
      displayName: value.displayName.trim(),
      description: value.description.trim(),
      adminEmail: value.adminEmail.trim(),
    }));
    await this.submitForm(
      this.tenantForm,
      this.tenantFormRoot().nativeElement,
      async () => {
        const model = this.formModel();
        const displayName = model.displayName.trim() || undefined;
        const description = model.description.trim();
        // 两组域名都整组提交：编辑时即按当前清单替换，空数组清空
        const { loginEmailDomains, siteHosts } = model;
        const dto = this.isEdit()
          ? ({
              name: this.isUnchangedName(model.name) ? model.name : model.name.trim(),
              displayName,
              description: description || null,
              loginEmailDomains,
              siteHosts,
            } satisfies UpdateTenantInputDto)
          : ({
              name: model.name.trim(),
              displayName,
              description: description || undefined,
              adminEmail: model.adminEmail.trim(),
              adminPassword: model.adminPassword,
              // 留空即不分库：传空数组而不是空串条目。界面只收默认库一条，
              // 契约本身支持多条命名连接（多服务部署时一次登记 default、billing……）
              connections: model.connectionString.trim()
                ? [
                    {
                      name: TENANT_DEFAULT_CONNECTION_NAME,
                      connectionString: model.connectionString,
                    },
                  ]
                : [],
              loginEmailDomains,
              siteHosts,
            } satisfies CreateTenantInputDto);

        try {
          await firstValueFrom(this.saveAction()(dto), { defaultValue: undefined });
        } catch (error) {
          // 站点域名全平台唯一：被别的租户占用时错误挂在这一组下，而不是只弹一条通用提示
          if (
            error instanceof ApplicationHttpError &&
            error.code === API_ERROR_CODES.tenantSiteHostTaken
          ) {
            return { kind: 'server', message: error.message, fieldTree: this.tenantForm.siteHosts };
          }
          throw error;
        }
        return undefined;
      },
      undefined,
      { 'connections[0].connectionString': this.tenantForm.connectionString },
    );
  }
}
//#if (!IncludeLocalization)

/** 不含本地化时的界面文案，与 `en.json` 同步。 */
const ENGLISH: Record<string, string> = {
  'tenants.editTitle': 'Edit tenant',
  'tenants.createTitle': 'New tenant',
  'tenants.editDescription':
    'Name identifies the tenant at sign-in; users enter it to select their tenant.',
  'tenants.fieldName': 'Name',
  'tenants.fieldDisplayName': 'Display name',
  'tenants.fieldDescription': 'Description',
  'tenants.fieldAdminEmail': 'Admin email',
  'tenants.fieldAdminPassword': 'Admin password',
  'tenants.fieldConnectionString': 'Connection string',
  'tenants.createConnectionHint':
    'Optional. Leave empty to keep this tenant in the database each service is already configured with. Sharding can only be decided here: the database must already exist and be migrated, and it cannot be changed afterwards without migrating the data.',
  'tenants.fieldLoginEmailDomains': 'Login email domains',
  'tenants.loginEmailDomainsHint':
    'Can be shared by several tenants; used to suggest the tenant on the sign-in page.',
  'tenants.loginEmailDomainPlaceholder': 'e.g. example.com',
  'tenants.fieldSiteHosts': 'Site hosts',
  'tenants.siteHostsHint':
    'Unique across the platform; the host name a request arrives at selects the tenant. Operations must set up the entry point and certificate.',
  'tenants.siteHostPlaceholder': 'e.g. portal.example.com',
  'tenants.addDomain': 'Add',
  'tenants.removeDomain': 'Remove',
  'validation.tenantDomainPattern':
    'Enter a domain such as example.com, without a port, path or wildcard.',
  'common.cancel': 'Cancel',
  'common.save': 'Save',
};
//#endif
