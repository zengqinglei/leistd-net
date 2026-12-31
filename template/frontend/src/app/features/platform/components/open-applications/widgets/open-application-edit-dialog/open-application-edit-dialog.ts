import {
  viewChild,
  ElementRef,
  inject,
  ChangeDetectionStrategy,
  Component,
  computed,
  DOCUMENT,
  effect,
  isDevMode,
  input,
  model,
  output,
  signal,
} from '@angular/core';
import { form, required, disabled, validate, FormField } from '@angular/forms/signals';
//#if (IncludeLocalization)
import { TranslocoDirective } from '@jsverse/transloco';
//#endif
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideGlobe, lucideMonitor, lucideServer } from '@ng-icons/lucide';
import { BrnDialogState } from '@spartan-ng/brain/dialog';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCheckboxImports } from '@spartan-ng/helm/checkbox';
import { HlmDialogImports } from '@spartan-ng/helm/dialog';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import { HlmSkeleton } from '@spartan-ng/helm/skeleton';
import { HlmSpinner } from '@spartan-ng/helm/spinner';
import { HlmSwitch } from '@spartan-ng/helm/switch';
import { firstValueFrom, Observable } from 'rxjs';

import { DialogClose } from '../../../../../../core/components/dialog-close/dialog-close';
import { injectFormSubmission } from '../../../../../../core/validation/form-submission';
import { isSubmittedInvalid } from '../../../../../../core/validation/submit-error-state-matcher';
import { DialogLoading } from '../../../../../../shared/components/dialog-loading/dialog-loading';
import { InfoHint } from '../../../../../../shared/components/info-hint/info-hint';
import { ReadonlyField } from '../../../../../../shared/components/readonly-field/readonly-field';
import { DialogFocus } from '../../../../../../shared/directives/dialog-focus';
import { ImeGuard } from '../../../../../../shared/directives/ime-guard';
import { KeepOpenOnHistory } from '../../../../../../shared/directives/keep-open-on-history';
//#if (!IncludeLocalization)
import { englishText } from '../../../../../../shared/utils/english-text';
//#endif
import {
  CreateOpenApplicationInputDto,
  OpenApplicationClientType,
  OpenApplicationOutputDto,
  OpenApplicationScopeOutputDto,
  OpenApplicationType,
  UpdateOpenApplicationInputDto,
} from '../../../../dtos/open-application.dto';
import { UriListEditor } from '../uri-list-editor/uri-list-editor';

/** 新建时选的类型；客户端类型、授权方式与默认会话绑定由它决定。 */
type OpenApplicationKind = 'server' | 'spa' | 'native';

interface OpenApplicationEditFormModel {
  clientId: string;
  displayName: string;
  homeUrl: string;
  showInSwitcher: boolean;
  applicationType: OpenApplicationType;
  clientType: OpenApplicationClientType;
  redirectUris: string[];
  postLogoutRedirectUris: string[];
  permissions: string[];
  requirements: string[];
  /** `null`：登记早于该设置，保存前须明确选择。 */
  sessionBound: boolean | null;
}

/** 三种类型都用授权码 + 刷新令牌；可用范围另以 `scp:` 追加。 */
const authorizationCodePermissions = [
  'ept:authorization',
  'ept:end_session',
  'ept:token',
  'gt:authorization_code',
  'gt:refresh_token',
  'rst:code',
];

const defaultScopes = ['openid', 'profile', 'email', 'roles', 'offline_access'];

/** 标准 scope 用本地译名，其余（服务 API）用服务端给的展示名。 */
const standardScopeLabelKeys: Readonly<Record<string, string>> = {
  openid: 'openApp.permission.scopeOpenid',
  profile: 'openApp.permission.scopeProfile',
  email: 'openApp.permission.scopeEmail',
  roles: 'openApp.permission.scopeRoles',
  offline_access: 'openApp.permission.scopeOfflineAccess',
};

const PKCE = 'ft:pkce';

@Component({
  selector: 'app-open-application-edit-dialog',
  imports: [
    DialogFocus,
    ImeGuard,
    KeepOpenOnHistory,
    DialogClose,
    FormField,
    HlmBadge,
    HlmButton,
    HlmInput,
    HlmSkeleton,
    HlmSpinner,
    HlmSwitch,
    NgIcon,
    ...HlmCheckboxImports,
    ...HlmDialogImports,
    ...HlmFieldImports,
    //#if (IncludeLocalization)
    TranslocoDirective,
    //#endif
    DialogLoading,
    InfoHint,
    ReadonlyField,
    UriListEditor,
  ],
  providers: [provideIcons({ lucideGlobe, lucideMonitor, lucideServer })],
  templateUrl: './open-application-edit-dialog.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OpenApplicationEditDialog {
  private readonly applicationFormRoot =
    viewChild.required<ElementRef<HTMLElement>>('applicationFormRoot');
  private readonly submitForm = injectFormSubmission();
  readonly sessionBoundInvalid = computed(() =>
    isSubmittedInvalid(this.applicationForm.sessionBound),
  );
  readonly saving = computed(() => this.applicationForm().submitting());
  //#if (!IncludeLocalization)
  protected readonly t = englishText(ENGLISH);
  //#endif
  readonly visible = model(false);
  readonly scopesLoading = input(false);
  readonly scopesError = input<string | null>(null);
  readonly reloadScopes = output<void>();
  readonly loading = input(false);
  readonly editing = input(false);
  readonly loadError = input<string | null>(null);
  readonly retry = output<void>();
  readonly application = input<OpenApplicationOutputDto | null>(null);
  /** 可授予的 scope，由父页面从服务端取得：服务端能签发哪些 scope（含配置的下游 API）只有它知道。 */
  readonly scopes = input<OpenApplicationScopeOutputDto[]>([]);
  readonly saveAction =
    input.required<
      (dto: CreateOpenApplicationInputDto | UpdateOpenApplicationInputDto) => Observable<unknown>
    >();

  protected readonly formModel = signal<OpenApplicationEditFormModel>(this.createEmptyModel());

  isEditMode = computed(() => this.editing() || !!this.application());
  isConfidentialClient = computed(() => this.formModel().clientType === 'confidential');

  protected readonly kinds: readonly { value: OpenApplicationKind; icon: string }[] = [
    { value: 'server', icon: 'lucideServer' },
    { value: 'spa', icon: 'lucideGlobe' },
    { value: 'native', icon: 'lucideMonitor' },
  ];
  /** 由登记的类型得出，不另存一份：编辑已有应用时同样适用。 */
  protected readonly kind = computed<OpenApplicationKind>(() => {
    const model = this.formModel();
    return model.applicationType === 'native'
      ? 'native'
      : model.clientType === 'confidential'
        ? 'server'
        : 'spa';
  });
  private readonly kindChosen = signal(false);
  protected readonly choosingKind = computed(
    () => this.visible() && !this.isEditMode() && !this.kindChosen(),
  );
  /** 授权方式是否就是类型的默认组合（授权码 + 刷新令牌）。 */
  protected readonly hasKindGrants = computed(() => {
    const grants = this.formModel().permissions.filter((item) => item.startsWith('gt:'));
    return (
      grants.length === 2 &&
      grants.includes('gt:authorization_code') &&
      grants.includes('gt:refresh_token')
    );
  });

  protected readonly redirectDraft = signal('');
  protected readonly postLogoutDraft = signal('');
  protected readonly dirty = computed(
    () => this.applicationForm().dirty() || !!this.redirectDraft() || !!this.postLogoutDraft(),
  );

  private readonly document = inject(DOCUMENT);
  /** 新建时的页面入口：两个弹窗交接后，关闭时焦点仍回到这里，而不是已移除的类型按钮。 */
  protected readonly opener = computed(() =>
    this.visible() && !this.isEditMode() ? (this.document.activeElement as HTMLElement) : null,
  );

  protected readonly callbackPlaceholder = computed(() =>
    this.kind() === 'native' ? 'my-app://oauth/callback' : 'https://example.com/callback',
  );
  protected readonly logoutPlaceholder = computed(() =>
    this.kind() === 'native'
      ? 'my-app://oauth/logout-callback'
      : 'https://example.com/logout-callback',
  );

  /**
   * 可勾选的范围。已停用或已移除的服务 API 不在目录里，但仍可能授予过存量应用：仍被选中的才列出，
   * 保存时原样带回（服务端保留原有的停用项）。
   */
  protected readonly scopeOptions = computed(() => {
    const offered = this.scopes();
    const retired = this.formModel()
      .permissions.filter((permission) => permission.startsWith('scp:'))
      .map((permission) => permission.slice('scp:'.length))
      .filter((name) => !offered.some((scope) => scope.name === name))
      .map((name) => ({ name, displayName: name }));
    return [...offered, ...retired].map((scope) => ({
      ...scope,
      labelKey: standardScopeLabelKeys[scope.name],
    }));
  });

  readonly applicationForm = form(this.formModel, (path) => {
    required(path.clientId, { when: () => !this.isEditMode() });
    disabled(path.clientId, { when: () => this.isEditMode() });
    validate(path.homeUrl, (ctx) => {
      const value = ctx.value();
      return (!value && !ctx.valueOf(path.showInSwitcher)) || this.validHomeUrl(value)
        ? null
        : { kind: 'uri' };
    });
    // 会话绑定没有安全的默认值：存量登记未设置时必须由管理员明确选择。
    validate(path.sessionBound, (ctx) => (ctx.value() === null ? { kind: 'required' } : null));
  });

  constructor() {
    // 同时依赖 visible 与 application：每次对话框打开都重置表单，避免新建模式残留上次输入
    // （application 信号从 null 到 null 不变化时 effect 不会重跑，需借 visible 触发）
    effect(() => {
      const application = this.application();
      if (!this.visible()) {
        return;
      }
      this.clearDrafts();
      if (application) {
        this.applicationForm().reset();
        this.formModel.set({
          clientId: application.clientId,
          displayName: application.displayName ?? '',
          homeUrl: application.homeUrl ?? '',
          showInSwitcher: application.showInSwitcher ?? false,
          applicationType: application.applicationType,
          clientType: application.clientType,
          redirectUris: [...application.redirectUris],
          postLogoutRedirectUris: [...application.postLogoutRedirectUris],
          permissions: [...application.permissions],
          requirements: [...application.requirements],
          // 编辑不重置：沿用已登记的值，未设置的保持未设置
          sessionBound: application.sessionBound ?? null,
        });
      } else {
        this.applicationForm().reset();
        this.formModel.set(this.createEmptyModel());
        this.kindChosen.set(false);
      }
    });
  }

  createEmptyModel(): OpenApplicationEditFormModel {
    return {
      clientId: '',
      displayName: '',
      homeUrl: '',
      showInSwitcher: false,
      applicationType: 'web',
      clientType: 'public',
      redirectUris: [],
      postLogoutRedirectUris: [],
      permissions: [...authorizationCodePermissions, ...defaultScopes.map((name) => `scp:${name}`)],
      requirements: [PKCE],
      // 新建默认是浏览器应用，随登录会话收敛
      sessionBound: true,
    };
  }

  /** 换成另一种类型时，按类型填的内容一并重置；名称与 Client ID 保留。 */
  protected chooseKind(kind: OpenApplicationKind): void {
    if (kind !== this.kind()) {
      this.formModel.update((model) => ({
        ...this.createEmptyModel(),
        clientId: model.clientId,
        displayName: model.displayName,
        applicationType: kind === 'native' ? 'native' : 'web',
        clientType: kind === 'server' ? 'confidential' : 'public',
        // 桌面与移动端持有自己的刷新令牌离线续期，不跟随浏览器登录会话
        sessionBound: kind !== 'native',
      }));
      this.clearDrafts();
    }
    this.kindChosen.set(true);
  }

  /** 回到选类型：已填的内容留着，再选同一种类型就接着填。 */
  protected backToKinds(): void {
    this.kindChosen.set(false);
  }

  private clearDrafts(): void {
    this.redirectDraft.set('');
    this.postLogoutDraft.set('');
  }

  private validHomeUrl(value: string): boolean {
    if (!/^https?:\/\//i.test(value) || value.length > 2048 || /\s/.test(value)) return false;
    try {
      const url = new URL(value);
      return (
        url.protocol === 'https:' ||
        (isDevMode() &&
          url.protocol === 'http:' &&
          (url.hostname === 'localhost' ||
            url.hostname === '[::1]' ||
            /^127(?:\.\d{1,3}){3}$/.test(url.hostname)))
      );
    } catch {
      return false;
    }
  }

  /** 建议值是服务端 Web 应用（BFF）的回调，只补空列表；管理员登记或修改过的始终保留。 */
  suggestCallbacks(): void {
    const model = this.formModel();
    // 编辑时首页没改就不补：只是经过这个框，不该多登记回调
    if (model.homeUrl === this.application()?.homeUrl) return;
    if (this.kind() !== 'server' || !this.validHomeUrl(model.homeUrl)) return;
    const home = new URL(model.homeUrl);
    home.search = '';
    home.hash = '';
    const base = home.href.replace(/\/$/, '');
    this.formModel.update((value) => ({
      ...value,
      redirectUris: value.redirectUris.length ? value.redirectUris : [`${base}/api/v1/auth/signin`],
      postLogoutRedirectUris: value.postLogoutRedirectUris.length
        ? value.postLogoutRedirectUris
        : [`${base}/api/v1/auth/signout`],
    }));
  }

  setShowInSwitcher(checked: boolean): void {
    this.applicationForm().markAsDirty();
    this.formModel.update((value) => ({ ...value, showInSwitcher: checked }));
    this.applicationForm.homeUrl().markAsTouched();
  }

  // hlm-switch 为 CVA（checked 非 ModelSignal），Signal Forms 的 [formField] 不适配；
  // 直接以 [checked]/(checkedChange) 回写模型信号。
  setSessionBound(checked: boolean): void {
    this.applicationForm().markAsDirty();
    this.formModel.update((model) => ({ ...model, sessionBound: checked }));
    this.applicationForm.sessionBound().markAsTouched();
  }

  /** 只增删范围：协议授权与登记时的特殊授权原样保留。 */
  protected toggleScope(name: string, checked: boolean): void {
    this.applicationForm().markAsDirty();
    const permission = `scp:${name}`;
    this.formModel.update((model) => ({
      ...model,
      permissions: checked
        ? [...model.permissions, permission]
        : model.permissions.filter((item) => item !== permission),
    }));
  }

  addRedirectUri(uri: string) {
    this.applicationForm().markAsDirty();
    this.formModel.update((model) => ({
      ...model,
      redirectUris: model.redirectUris.includes(uri)
        ? model.redirectUris
        : [...model.redirectUris, uri],
    }));
  }

  addPostLogoutRedirectUri(uri: string) {
    this.applicationForm().markAsDirty();
    this.formModel.update((model) => ({
      ...model,
      postLogoutRedirectUris: model.postLogoutRedirectUris.includes(uri)
        ? model.postLogoutRedirectUris
        : [...model.postLogoutRedirectUris, uri],
    }));
  }

  removeRedirectUri(uri: string) {
    this.applicationForm().markAsDirty();
    this.formModel.update((model) => ({
      ...model,
      redirectUris: model.redirectUris.filter((item) => item !== uri),
    }));
  }

  removePostLogoutRedirectUri(uri: string) {
    this.applicationForm().markAsDirty();
    this.formModel.update((model) => ({
      ...model,
      postLogoutRedirectUris: model.postLogoutRedirectUris.filter((item) => item !== uri),
    }));
  }

  /** 两个弹窗交接时，前一个的关闭不算整体关闭；其余关闭（如随导航关闭）同步给父级。 */
  protected onDialogStateChange(state: BrnDialogState, step: 'kind' | 'form'): void {
    if (state === 'closed' && this.choosingKind() === (step === 'kind')) this.visible.set(false);
  }

  async save(): Promise<void> {
    if (this.loading() || this.loadError() || this.scopesLoading() || this.scopesError()) return;
    this.formModel.update((value) => ({
      ...value,
      clientId: value.clientId.trim(),
      displayName: value.displayName.trim(),
    }));
    await this.submitForm(
      this.applicationForm,
      this.applicationFormRoot().nativeElement,
      async () => {
        const model = this.formModel();
        // 校验已保证有值
        const sessionBound = model.sessionBound === true;
        // 服务端对所有授权码请求强制 PKCE；早期登记缺这一项时随保存补齐
        const requirements = model.requirements.includes(PKCE)
          ? model.requirements
          : [...model.requirements, PKCE];
        if (this.isEditMode()) {
          await firstValueFrom(
            this.saveAction()({
              displayName: model.displayName,
              homeUrl: model.homeUrl,
              showInSwitcher: model.applicationType === 'web' && model.showInSwitcher,
              applicationType: model.applicationType,
              clientType: model.clientType,
              redirectUris: model.redirectUris,
              postLogoutRedirectUris: model.postLogoutRedirectUris,
              permissions: model.permissions,
              requirements,
              sessionBound,
            }),
            { defaultValue: undefined },
          );
          return;
        }

        await firstValueFrom(
          this.saveAction()({
            clientId: model.clientId.trim(),
            displayName: model.displayName,
            homeUrl: model.homeUrl,
            showInSwitcher: model.applicationType === 'web' && model.showInSwitcher,
            applicationType: model.applicationType,
            clientType: model.clientType,
            redirectUris: model.redirectUris,
            postLogoutRedirectUris: model.postLogoutRedirectUris,
            permissions: model.permissions,
            requirements,
            sessionBound,
          }),
          { defaultValue: undefined },
        );
      },
    );
  }
}
//#if (!IncludeLocalization)

/** 不含本地化时的界面文案，与 `en.json` 同步。 */
const ENGLISH: Record<string, string> = {
  'app.startup.loading': 'Loading...',
  'common.retry': 'Retry',
  'openApp.dialog.editHeader': 'Edit open application',
  'openApp.dialog.createHeader': 'New open application',
  'openApp.action.back': 'Back',
  'openApp.kind.prompt': 'Choose a type first. It decides the client type, grants and PKCE.',
  'openApp.kind.server': 'Server-side web app',
  'openApp.kind.spa': 'Single-page app',
  'openApp.kind.native': 'Desktop or mobile app',
  'openApp.kind.description.server':
    'A website with a backend that keeps the client secret on the server.',
  'openApp.kind.description.spa':
    'Runs entirely in the browser without a backend, so it cannot keep a secret.',
  'openApp.kind.description.native':
    "Installed on the user's device. Calls back through a custom scheme or a loopback address.",
  'openApp.kind.summaryLabel': 'What this type sets',
  'openApp.kind.summary.confidential':
    'Confidential client · authorization code and refresh token · PKCE required. The secret is shown only once.',
  'openApp.kind.summary.public':
    'Public client without a secret · authorization code and refresh token · PKCE required.',
  'openApp.homeUrl.hint': 'Absolute HTTPS URL. Development allows HTTP loopback addresses.',
  'openApp.homeUrl.hintPrefill':
    'Absolute HTTPS URL. Development allows HTTP loopback addresses. Empty callback lists are prefilled as suggestions.',
  'openApp.field.scopes': 'Scopes',
  'openApp.permission.scopeOpenid': 'Identity',
  'openApp.permission.scopeProfile': 'Profile',
  'openApp.permission.scopeEmail': 'Email',
  'openApp.permission.scopeRoles': 'Roles',
  'openApp.permission.scopeOfflineAccess': 'Offline access',
  'openApp.dialog.loading': 'Loading open application...',
  'openApp.field.homeUrl': 'Home URL',
  'openApp.homeUrl.invalid':
    'Enter an absolute HTTPS URL (HTTP loopback is allowed in development).',
  'openApp.field.showInSwitcher': 'Show in system switcher',
  'openApp.field.displayName': 'Application name',
  'openApp.field.displayNamePlaceholder': 'e.g. Order portal',
  'openApp.field.clientId': 'Client ID',
  'openApp.field.clientIdPlaceholder': 'e.g. order-portal',
  'openApp.field.redirectUris': 'Redirect URIs',
  'openApp.redirectUri.hint': 'Callback URI after sign-in completes',
  'common.add': 'Add',
  'openApp.redirectUri.invalid': 'Please enter a valid absolute URI without a fragment.',
  'openApp.redirectUri.empty': 'No Redirect URI configured yet',
  'common.remove': 'Remove',
  'openApp.field.postLogoutRedirectUris': 'Post Logout Redirect URIs',
  'openApp.postLogoutUri.hint': 'Redirect URI after logout',
  'openApp.postLogoutUri.empty': 'No Post Logout Redirect URI configured yet',
  'openApp.sessionBound.title': 'Bound to the sign-in session',
  'openApp.sessionBound.hint':
    'Authorization codes and refresh tokens stop working once the user signs out, the device is revoked, or the session goes idle. Turn on for browser (BFF) clients; turn off for offline clients that must keep refreshing.',
  'openApp.sessionBound.unset':
    'This application was registered before session binding existed. Choose explicitly before saving.',
  'common.cancel': 'Cancel',
  'common.save': 'Save',
};
//#endif
