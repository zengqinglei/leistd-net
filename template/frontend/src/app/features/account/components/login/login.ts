import {
  viewChild,
  ElementRef,
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  effect,
  inject,
  OnInit,
  signal,
  untracked,
} from '@angular/core';
//#if (IncludeMultiTenancy)
import { disabled, form, minLength, maxLength, required, FormField } from '@angular/forms/signals';
//#else
import { form, minLength, maxLength, required, FormField } from '@angular/forms/signals';
//#endif
import { ActivatedRoute, Router, RouterModule } from '@angular/router';
//#if (IncludeLocalization)
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
//#endif
import { NgIcon, provideIcons } from '@ng-icons/core';
import {
  lucideBuilding2,
  lucideCircleAlert,
  lucideFingerprint,
  lucideInfo,
  lucideEye,
  lucideEyeOff,
} from '@ng-icons/lucide';
import { toast } from '@spartan-ng/brain/sonner';
import { HlmAlertImports } from '@spartan-ng/helm/alert';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmCheckbox } from '@spartan-ng/helm/checkbox';
import { HlmFieldImports } from '@spartan-ng/helm/field';
import { HlmInput } from '@spartan-ng/helm/input';
import {
  HlmInputGroup,
  HlmInputGroupInput,
  HlmInputGroupButton,
} from '@spartan-ng/helm/input-group';
//#if (IncludeMultiTenancy)
import { HlmSelectImports } from '@spartan-ng/helm/select';
//#endif
import { HlmSkeleton } from '@spartan-ng/helm/skeleton';
import { HlmSpinner } from '@spartan-ng/helm/spinner';
import { lastValueFrom } from 'rxjs';

import { API_ERROR_CODES } from '../../../../core/errors/api-error-codes';
import {
  ApplicationHttpError,
  applicationErrorMessage,
} from '../../../../core/errors/application-http-error';
import { MOCKED_URL } from '../../../../core/mock/mocked-url';
import { ReturnUrlService } from '../../../../core/routing/return-url-service';
import { AuthService } from '../../../../core/services/auth-service';
import { SecurityConfigService } from '../../../../core/services/security-config-service';
import { SessionContextService } from '../../../../core/services/session-context-service';
//#if (IncludeMultiTenancy)
import { TenantContextService } from '../../../../core/services/tenant-context-service';
//#endif
import { injectFormSubmission } from '../../../../core/validation/form-submission';
import { PASSWORD_MAX_LENGTH } from '../../../../core/validation/password-rule';
import {
  getPasskey,
  isConditionalMediationAvailable,
  passkeySupport,
} from '../../../../core/webauthn/webauthn';
import {
  classifyWebAuthnError,
  isWebAuthnError,
  WebAuthnFailure,
} from '../../../../core/webauthn/webauthn-error';
import { ImeGuard } from '../../../../shared/directives/ime-guard';
import { WebAuthnJson } from '../../../../shared/dtos/account-security.dto';
//#if (!IncludeLocalization)
import { englishText } from '../../../../shared/utils/english-text';
//#endif
//#if (IncludeMultiTenancy)
import { EmailDomainTenantOutputDto } from '../../dtos/tenant-by-email-domain.dto';
//#endif
import { AccountService } from '../../services/account-service';
//#if (IncludeMultiTenancy)
import { hostTenantProbe } from '../../utils/host-tenant-probe';
//#endif
import { injectLoginCompletion } from '../../utils/login-completion';
//#if (ExternalLogin)
import { ExternalLoginButtons } from '../../widgets/external-login-buttons/external-login-buttons';
//#endif
import { AuthShell } from '../auth-shell/auth-shell';

@Component({
  selector: 'app-login',
  standalone: true,
  imports: [
    ImeGuard,
    FormField,
    RouterModule,
    NgIcon,
    ...HlmAlertImports,
    HlmButton,
    HlmCheckbox,
    HlmInput,
    HlmSkeleton,
    HlmSpinner,
    HlmInputGroup,
    HlmInputGroupInput,
    HlmInputGroupButton,
    ...HlmFieldImports,
    //#if (IncludeMultiTenancy)
    ...HlmSelectImports,
    //#endif
    //#if (IncludeLocalization)
    TranslocoDirective,
    //#endif
    AuthShell,
    //#if (ExternalLogin)
    ExternalLoginButtons,
    //#endif
  ],
  // prettier-ignore
  providers: [
    provideIcons({
      lucideBuilding2,
      lucideCircleAlert,
      lucideFingerprint,
      lucideInfo,
      lucideEye,
      lucideEyeOff,
    }),
  ],
  templateUrl: './login.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Login implements OnInit {
  private readonly loginFormRoot = viewChild.required<ElementRef<HTMLElement>>('loginFormRoot');
  private readonly submitForm = injectFormSubmission();
  private authService = inject(AuthService);
  private readonly sessionContext = inject(SessionContextService);
  private readonly completeLogin = injectLoginCompletion();
  /** 租户关闭自助注册时不给注册入口。 */
  private readonly securityConfig = inject(SecurityConfigService);
  protected readonly registrationOpen = this.securityConfig.registrationOpen;
  protected readonly allowKeepSignedIn = computed(
    () => this.securityConfig.config()?.allowKeepSignedIn === true,
  );
  protected readonly keepSignedIn = signal(false);
  protected readonly wantsKeepSignedIn = computed(
    () => this.allowKeepSignedIn() && this.keepSignedIn(),
  );
  private route = inject(ActivatedRoute);
  private router = inject(Router);
  private readonly returnUrls = inject(ReturnUrlService);
  //#if (IncludeLocalization)
  private readonly transloco = inject(TranslocoService);
  //#else
  protected readonly t = englishText(ENGLISH);
  //#endif
  //#if (IncludeMultiTenancy)
  protected readonly tenantContext = inject(TenantContextService);
  //#endif

  private _isLoading = signal(false);
  public readonly isLoading = computed(() => this._isLoading() || this.loginForm().submitting());

  protected readonly showPassword = signal(false);

  /**
   * 凭据被拒（用户名或密码不对、账号已锁定等）时服务端给出的原因，就地显示在"登录"按钮上方；
   * 改动任一输入即清掉。连不上服务器这类全局问题仍用 toast。
   */
  protected readonly loginError = signal<string | null>(null);

  // 登录接口由 Mock 应答时才提示演示账号：只 Mock 了别的模块时，演示账号登不进真实后端
  public readonly isMockEnabled = signal(inject(MOCKED_URL)(AuthService.loginUrl));
  /**
   * 登录完成后回到的地址（OIDC 授权回跳等）。外部登录与去找回页都原样带上它，找回后回到登录页仍能接续；
   * 是否可接续只在登录完成时由 ReturnUrlService 判定。
   */
  protected readonly returnUrl = this.route.snapshot.queryParamMap.get('returnUrl');

  //#if (IncludeMultiTenancy)
  /** 邮箱域名命中多个租户时的候选，由本人选一个；命中 0、1 个时为空。 */
  readonly tenantCandidates = signal<EmailDomainTenantOutputDto[]>([]);

  //#endif
  private readonly model = signal({
    usernameOrEmail: '',
    password: '',
    //#if (IncludeMultiTenancy)
    /** 从 {@link tenantCandidates} 里选定的租户名。 */
    tenantChoice: '',
    //#endif
  });

  readonly loginForm = form(this.model, (path) => {
    required(path.usernameOrEmail);
    minLength(path.usernameOrEmail, 3);
    maxLength(path.usernameOrEmail, 256);
    required(path.password);
    // 登录只设防滥用上限，不校验口令策略：策略生效前设置的旧口令也必须能登录。
    maxLength(path.password, PASSWORD_MAX_LENGTH);
    //#if (IncludeMultiTenancy)
    required(path.tenantChoice, {
      when: () => this.tenantCandidates().length > 1,
      error: { kind: 'tenantChoiceRequired' },
    });
    // 与「切换租户」同一把锁：认证在途不许改选
    disabled(path.tenantChoice, () => this.tenantChangeBlocked());
    //#endif
  });

  /**
   * 带去找回页的预填：填的是邮箱就带上，省得再输一遍。走导航状态而不是查询串：邮箱不进地址栏，
   * 也不随地址进 Referer（导航状态本身会写入 history.state）。
   */
  protected readonly forgotPasswordState = computed(() => {
    const value = this.model().usernameOrEmail.trim();
    return value.includes('@') ? { email: value } : {};
  });

  private readonly accountService = inject(AccountService);
  private readonly destroyRef = inject(DestroyRef);
  /**
   * 页面已离开（如在途时转去找回密码）：认证结果不再由它收尾，不记住租户、不导航，
   * 以免旧响应写入新页面上改过的租户、把用户从别处拉去第二步。
   */
  private destroyed = false;

  /** 这一次收到 `Auth:PasskeyUnavailable`（部署此刻没配）：收起通行密钥的入口。 */
  private readonly passkeyWithdrawn = signal(false);
  /**
   * 给出"用通行密钥登录"与用户名框里的条件式自动填充：部署配了依赖方（注册摘要的 `passkeysAvailable`），
   * 且浏览器支持、在安全上下文里。取回摘要前不给，免得给了又收；那段时间由 {@link passkeyPending} 占位。
   */
  protected readonly showPasskey = computed(
    () =>
      passkeySupport() === 'supported' &&
      this.securityConfig.config()?.passkeysAvailable === true &&
      !this.passkeyWithdrawn(),
  );
  /**
   * 摘要还没回来（`undefined`）而浏览器能用通行密钥：先占住按钮的位置，回来后等高换成按钮，
   * 下方的外部登录与注册入口不跳动。取不到（`null`）、部署没配或浏览器不支持时不占位。
   */
  protected readonly passkeyPending = computed(
    () => passkeySupport() === 'supported' && this.securityConfig.config() === undefined,
  );
  /** 通行密钥登录在途（按钮发起，或从自动填充选中后提交断言）。 */
  protected readonly passkeyBusy = signal(false);
  /** 通行密钥在浏览器这一侧没成：按归类就地说明，不显示浏览器原文；改动输入或再试时清掉。 */
  protected readonly passkeyFailure = signal<WebAuthnFailure | null>(null);
  private conditionalRenewal: ReturnType<typeof setTimeout> | undefined;
  /** 进行中的条件式请求；换成按钮发起或离开页面时中止。 */
  private conditionalRequest: AbortController | null = null;

  constructor() {
    // 进入登录页时取当前注册策略，决定是否给出注册入口与通行密钥
    this.securityConfig.refresh();

    // 条件式界面：用户名框在场、入口可用、没有别的通行密钥请求在途时挂一个请求，等本人在自动填充里选中。
    // 仪式在取选项时绑定租户，换了租户就重新挂
    effect(() => {
      const ready = this.showPasskey() && !this.authBlocked() && !this.passkeyBusy();
      //#if (IncludeMultiTenancy)
      this.tenantContext.current();
      //#endif
      untracked(() => {
        this.stopConditionalRequest();
        if (ready) {
          void this.startConditionalRequest();
        }
      });
    });
    this.destroyRef.onDestroy(() => {
      this.destroyed = true;
      this.stopConditionalRequest();
    });
  }

  ngOnInit(): void {
    // 普通登录清理旧主体；重新认证保留当前上下文并始终显示表单，凭据成功后再替换。
    // 清理会话属于改变会话状态的流程，不放构造函数。
    if (this.route.snapshot.queryParamMap.get('reauthenticate') !== 'true') {
      this.sessionContext.clear();
    }
  }

  async onSubmit() {
    this.model.update((value) => ({ ...value, usernameOrEmail: value.usernameOrEmail.trim() }));
    //#if (IncludeMultiTenancy)
    // 填的是邮箱时先等同一次邮箱域名查询落定（直接回车、自动填充都没有失焦）：
    // 命中多个时候选随即出现，未选的话下面的校验挡住提交
    const submitted = this.model().usernameOrEmail;
    await this.lookupEmailDomain();
    // 等待期间离开了页面或改了用户名：这次提交作废（否则会把新用户名发给旧查询选出的租户）
    if (this.destroyed || this.model().usernameOrEmail !== submitted) {
      return;
    }
    //#endif
    await this.submitForm(this.loginForm, this.loginFormRoot().nativeElement, async () => {
      // 租户上下文没定案就不发认证请求。按钮已经禁用，这里再挡一次是因为回车提交、
      // 以及探测在"表单填完、按钮刚点下"之间才失败的时序都绕不过表单事件。
      if (this.authBlocked()) {
        return;
      }

      this._isLoading.set(true);
      this.loginError.set(null);
      // 已发起整页离开时不复位加载态：旧页面要等一会儿才卸载，复位会让按钮在离开前先恢复一下
      let left = false;

      try {
        const { usernameOrEmail, password } = this.model();

        const loginInput = {
          usernameOrEmail,
          password,
          ...(this.wantsKeepSignedIn() ? { keepSignedIn: true } : {}),
        };
        const returnUrl = this.route.snapshot.queryParamMap.get('returnUrl');

        const result = await lastValueFrom(this.authService.login(loginInput));
        if (this.destroyed) {
          return;
        }
        //#if (IncludeMultiTenancy)
        // 口令已被接受（含尚待第二步）：此时才把这个租户记为下次的预选，第二步页刷新也靠它带对租户
        this.tenantContext.remember();
        //#endif
        if (result?.requiresTwoFactor) {
          // 还要第二步：服务端只写了待完成登录的临时 Cookie，第二步在独立页面完成，刷新也能接着做
          await this.router.navigateByUrl(this.returnUrls.twoFactorLogin(returnUrl));
          return;
        }

        left = (await this.completeLogin(returnUrl)) === 'left';
      } catch (error) {
        if (isRejection(error)) {
          this.loginError.set(applicationErrorMessage(error));
          return;
        }
        //#if (IncludeLocalization)
        toast.error(this.transloco.translate('account.login.loginFailed'), {
          description: applicationErrorMessage(error),
        });
        //#else
        toast.error('Login failed', { description: applicationErrorMessage(error) });
        //#endif
      } finally {
        if (!left) {
          this._isLoading.set(false);
        }
      }
    });
  }

  /**
   * 免口令登录通过、会话已下发：接着收尾。
   * @returns 是否已发起整页离开（离开时加载态不复位，原因见 {@link onSubmit}）。
   */
  private async onSignedIn(): Promise<boolean> {
    if (this.destroyed) {
      return false;
    }
    //#if (IncludeMultiTenancy)
    this.tenantContext.remember();
    //#endif
    this._isLoading.set(true);
    let left = false;
    try {
      left =
        (await this.completeLogin(this.route.snapshot.queryParamMap.get('returnUrl'))) === 'left';
    } catch (error) {
      //#if (IncludeLocalization)
      toast.error(this.transloco.translate('account.login.loginFailed'), {
        description: applicationErrorMessage(error),
      });
      //#else
      toast.error('Login failed', { description: applicationErrorMessage(error) });
      //#endif
    } finally {
      if (!left) {
        this._isLoading.set(false);
      }
    }
    return left;
  }

  /** 改动任一输入：上一次被拒的原因不再对应当前填写的内容。 */
  protected clearLoginError(): void {
    this.loginError.set(null);
    this.passkeyFailure.set(null);
  }

  /** 本人点"用通行密钥登录"：先中止条件式请求（浏览器同一时刻只认一个），再取选项、调起浏览器。 */
  protected async signInWithPasskey(): Promise<void> {
    if (this.passkeyBusy() || this.isLoading() || this.authBlocked()) {
      return;
    }

    this.stopConditionalRequest();
    this.passkeyBusy.set(true);
    this.loginError.set(null);
    this.passkeyFailure.set(null);
    // 已发起整页离开时保持忙碌，见 onSubmit
    let left = false;
    try {
      const { options, ceremony } = await lastValueFrom(this.accountService.beginPasskeySignIn());
      const credential = await getPasskey(options);
      left = await this.completePasskeySignIn(ceremony ?? '', credential);
    } catch (error) {
      this.showPasskeyError(error);
    } finally {
      if (!left) {
        this.passkeyBusy.set(false);
      }
    }
  }

  private async startConditionalRequest(): Promise<void> {
    const controller = new AbortController();
    this.conditionalRequest = controller;
    if (!(await isConditionalMediationAvailable()) || controller.signal.aborted) {
      return;
    }

    let ceremony: string;
    let credential: WebAuthnJson;
    try {
      const result = await lastValueFrom(this.accountService.beginPasskeySignIn());
      if (controller.signal.aborted) {
        return;
      }
      ceremony = result.ceremony ?? '';
      // 服务端仪式五分钟到期；自动填充可能久挂，提前重挂避免本人白做一次验证。
      this.conditionalRenewal = setTimeout(() => {
        this.stopConditionalRequest();
        void this.startConditionalRequest();
      }, 270_000);
      credential = await getPasskey(result.options, {
        mediation: 'conditional',
        signal: controller.signal,
      });
    } catch (error) {
      // 自动填充只是捷径：取不到选项、浏览器失败都不打扰本人，按钮照样可用；部署没配时收起入口
      if (!controller.signal.aborted && this.isPasskeyUnavailable(error)) {
        this.passkeyWithdrawn.set(true);
      }
      return;
    } finally {
      if (this.conditionalRequest === controller) {
        clearTimeout(this.conditionalRenewal);
        this.conditionalRenewal = undefined;
      }
    }
    if (this.conditionalRequest === controller) {
      this.conditionalRequest = null;
    }

    this.passkeyBusy.set(true);
    this.loginError.set(null);
    this.passkeyFailure.set(null);
    let left = false;
    try {
      left = await this.completePasskeySignIn(ceremony, credential);
    } catch (error) {
      this.showPasskeyError(error);
    } finally {
      if (!left) {
        this.passkeyBusy.set(false);
      }
    }
  }

  private stopConditionalRequest(): void {
    clearTimeout(this.conditionalRenewal);
    this.conditionalRenewal = undefined;
    this.conditionalRequest?.abort();
    this.conditionalRequest = null;
  }

  /**
   * 交回断言；通过即下发会话，之后与口令登录同一条收尾（不再要求第二步）。
   * @returns 是否已发起整页离开。
   */
  private async completePasskeySignIn(
    ceremony: string,
    credential: WebAuthnJson,
  ): Promise<boolean> {
    await lastValueFrom(
      this.accountService.completePasskeySignIn({
        ceremony,
        credential,
        ...(this.wantsKeepSignedIn() ? { keepSignedIn: true } : {}),
      }),
    );
    return this.onSignedIn();
  }

  private showPasskeyError(error: unknown): void {
    if (isWebAuthnError(error)) {
      this.passkeyFailure.set(classifyWebAuthnError(error));
      return;
    }
    if (this.isPasskeyUnavailable(error)) {
      this.passkeyWithdrawn.set(true);
    }
    if (isRejection(error)) {
      this.loginError.set(applicationErrorMessage(error));
      return;
    }
    //#if (IncludeLocalization)
    toast.error(this.transloco.translate('account.login.loginFailed'), {
      description: applicationErrorMessage(error),
    });
    //#else
    toast.error('Login failed', { description: applicationErrorMessage(error) });
    //#endif
  }

  private isPasskeyUnavailable(error: unknown): boolean {
    return (
      error instanceof ApplicationHttpError && error.code === API_ERROR_CODES.passkeyUnavailable
    );
  }

  //#if (IncludeMultiTenancy)
  // 租户选择：确认后写入本地上下文，登录请求由拦截器附租户提示头；不选即宿主登录。
  readonly tenantName = signal('');

  /** 主机名探测（与找回密码页共用）：定案前认证入口一律等待，见 {@link hostTenantProbe}。 */
  private readonly probe = hostTenantProbe();
  readonly hostProbe = this.probe.decision;
  /** 租户区的错误说明（词条键）：探测失败或域名指向的租户不可用。 */
  readonly tenantError = this.probe.error;
  readonly tenantLocked = this.probe.locked;

  /** 租户区不接受操作：探测未回来、失败或已定案；只有 `undecided` 开放手选。 */
  readonly tenantSelectionBlocked = computed(
    () => this.hostProbe() !== 'undecided' || this.tenantLocked(),
  );

  /**
   * 认证在途（口令、通行密钥，从发起到交接完成）也不许改租户：成功后记住的、第二步沿用的都是当前租户，
   * 中途改了就与已发出的请求对不上。与 {@link tenantSelectionBlocked} 分开：只禁用，不收起「切换租户」。
   */
  readonly tenantChangeBlocked = computed(
    () => this.tenantSelectionBlocked() || this.isLoading() || this.passkeyBusy(),
  );

  /**
   * 租户上下文未定案时认证入口一律等待。与 {@link tenantSelectionBlocked} 不同：已定案时
   * 不许选择但允许登录；探测未回来或失败时提交会落到与界面不一致的上下文。
   */
  readonly authBlocked = this.probe.blocked;

  /** 重试域名探测：瞬时故障不该只剩刷新整页（表单可能已填好）。 */
  retryHostProbe(): Promise<void> {
    return this.probe.retry();
  }

  async onConfirmTenant(): Promise<void> {
    const name = this.tenantName().trim();
    // 探测未回来 / 域名已定案时不接受手选：前者会被随后的探测结果覆盖，后者本就不该能改；认证在途同样不接受。
    if (!name || this.tenantChangeBlocked()) {
      return;
    }

    this.tenantError.set(null);

    // 不向服务端确认这个租户是否存在：那会让任何人靠这个接口枚举租户。
    // 名字直接写进上下文（只在内存，凭据被接受后才记住）；租户不存在或已停用时，请求会被中间件按统一的 404 挡住
    // （两种情形不区分，停用状态本身也是情报），不是由登录接口判凭据。
    this.tenantContext.set(name);
    this.tenantName.set('');
    this.leaveTenantCandidates();
    // 上一个租户下的拒绝原因（凭据不对、已锁定）不再对应新的上下文
    this.loginError.set(null);
  }

  clearTenant(): void {
    // 与手选同一条闸门：清除也是一次手动改租户，探测未回来或失败时同样不该放行。
    if (this.tenantChangeBlocked()) {
      return;
    }

    this.tenantContext.clear();
    this.tenantError.set(null);
    this.loginError.set(null);
    this.leaveTenantCandidates();
  }

  /** 手填或清除租户以手动选择为准：收起邮箱域名候选，租户行、下拉与请求只剩一份选定状态。 */
  private leaveTenantCandidates(): void {
    this.tenantCandidates.set([]);
    this.model.update((model) => ({ ...model, tenantChoice: '' }));
    // 手动定案后，进行中的查询结果作废；同一域名后续提交沿用手动结果，不再查
    const domain = this.emailDomainOf(this.model().usernameOrEmail);
    this.emailDomainLookup = domain ? { domain, done: Promise.resolve() } : null;
  }

  private emailDomainOf(usernameOrEmail: string): string {
    const value = usernameOrEmail.trim();
    const at = value.lastIndexOf('@');
    return at >= 0
      ? value
          .slice(at + 1)
          .replace(/\.$/, '')
          .toLowerCase()
      : '';
  }

  /** 进行中或已落定的邮箱域名查询：同一域名只查一次，失焦与提交共用。 */
  private emailDomainLookup: { domain: string; done: Promise<void> } | null = null;

  /**
   * 按用户名里的邮箱域名推荐租户（用户名框失焦、提交前）。只在域名不表态（`undecided`）时查：
   * 命中 1 个直接切到它（与手填同一入口），命中多个列出候选由本人选，0 个或查询失败不改变当前租户。
   * 域名变了先清掉上一组候选。
   */
  lookupEmailDomain(): Promise<void> {
    if (this.hostProbe() !== 'undecided') {
      return Promise.resolve();
    }
    const domain = this.emailDomainOf(this.model().usernameOrEmail);
    if (this.emailDomainLookup?.domain !== domain) {
      this.tenantCandidates.set([]);
      this.model.update((model) => ({ ...model, tenantChoice: '' }));
      if (domain) {
        const lookup = { domain, done: Promise.resolve() };
        lookup.done = this.findTenants(lookup);
        this.emailDomainLookup = lookup;
      } else {
        this.emailDomainLookup = null;
      }
    }
    return this.emailDomainLookup?.done ?? Promise.resolve();
  }

  private async findTenants(lookup: { domain: string }): Promise<void> {
    const domain = lookup.domain;
    let tenants: EmailDomainTenantOutputDto[] = [];
    try {
      tenants = (await lastValueFrom(this.accountService.findTenantsByEmailDomain(domain))).tenants;
    } catch {
      // 只是推荐：查不到按零命中处理，仍可手工切换租户
    }
    // 只认仍是当前那次查询、且输入框仍是这个域名的结果：手动定案或改了邮箱后迟到的结果作废
    if (
      this.destroyed ||
      this.emailDomainLookup !== lookup ||
      this.emailDomainOf(this.model().usernameOrEmail) !== domain ||
      this.tenantChangeBlocked()
    ) {
      return;
    }
    if (tenants.length === 1) {
      this.useTenant(tenants[0].name);
    } else if (tenants.length > 1) {
      this.tenantCandidates.set(tenants);
    }
  }

  /** 从候选里选定租户：与手填同一入口。 */
  onTenantChosen(name: string | null | undefined): void {
    if (name && !this.tenantChangeBlocked()) {
      this.useTenant(name);
    }
  }

  private useTenant(name: string): void {
    this.tenantContext.set(name);
    this.tenantError.set(null);
    this.loginError.set(null);
  }

  /** 「切换租户」展开的输入框；默认收起，只显示当前租户一行。 */
  readonly tenantEditing = signal(false);

  /** 应用输入框里的租户：填了名称切到该租户，留空回到宿主。 */
  async applyTenantInput(): Promise<void> {
    if (this.tenantChangeBlocked()) {
      return;
    }
    if (this.tenantName().trim()) {
      await this.onConfirmTenant();
    } else {
      this.clearTenant();
    }
    this.tenantEditing.set(false);
  }
  //#else
  readonly authBlocked = signal(false);
  //#endif
}
/**
 * 服务端以 Problem Details 拒绝了这次填写（登录是写请求，5xx 已归为 `uncertain`，`problem` 只剩按内容拒绝）：
 * 原因就地显示；断网、服务故障与无法识别的响应不在此列。
 */
function isRejection(error: unknown): error is ApplicationHttpError {
  return error instanceof ApplicationHttpError && error.category === 'problem';
}
//#if (!IncludeLocalization)

/** 不含本地化时的界面文案，与 `en.json` 同步。 */
const ENGLISH: Record<string, string> = {
  'account.login.title': 'Welcome back',
  'account.login.tenant': 'Tenant',
  'account.login.tenantHost': 'Host',
  'account.login.tenantSwitch': 'Switch tenant',
  'account.login.tenantFromDomain': 'Determined by the site address.',
  'account.login.tenantPlaceholder': 'Tenant name, leave empty for host',
  'account.login.tenantConfirm': 'Confirm',
  'account.login.tenantResolving': 'Identifying tenant from the site address…',
  'account.login.tenantProbeRetry': 'Retry',
  'account.login.usernameOrEmail': 'Username or Email',
  'account.login.usernameOrEmailPlaceholder': 'Please enter your username or email',
  'account.login.password': 'Password',
  'account.login.passwordPlaceholder': 'Please enter your password',
  'account.login.forgotPassword': 'Forgot password?',
  'common.hidePassword': 'Hide password',
  'common.showPassword': 'Show password',
  'account.login.noAccount': "Don't have an account? ",
  'account.login.registerNow': 'Sign up',
  'account.login.submit': 'Sign in',
  'account.login.passkey': 'Sign in with a passkey',
  'account.login.passkeyCancelled': 'The passkey request was cancelled. Try again when ready.',
  'account.login.passkeyFailed':
    "The passkey couldn't be used. Try again, or sign in with your password.",
  //#if (ExternalLogin)
  'account.login.or': 'Or continue with',
  //#endif
  'account.login.keepSignedIn': 'Keep me signed in',
  'account.login.testAccount': 'Development test account',
  'account.login.tenantUnavailable':
    'The tenant this address points to is unavailable. Contact your administrator.',
  'account.login.tenantProbeFailed':
    'Could not determine the tenant for this address. Check your connection and try again.',
  'account.login.tenantChoice': 'Choose tenant',
  'account.login.tenantChoiceHint':
    'Several tenants use this email domain. Choose the one to sign in to.',
  'account.login.tenantChoicePlaceholder': 'Choose a tenant',
};
//#endif
