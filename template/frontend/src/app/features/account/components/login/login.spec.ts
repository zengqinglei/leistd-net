import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { WritableSignal, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
//#if (IncludeLocalization)
import { provideTranslocoScope, TranslocoService } from '@jsverse/transloco';
//#endif
import { provideErrorStateMatcher } from '@spartan-ng/brain/forms';
import { toast } from '@spartan-ng/brain/sonner';
// prettier-ignore
import {
  of, throwError,
  //#if (IncludeMultiTenancy || ExternalLogin)
  Observable,
  //#endif
  //#if (IncludeMultiTenancy)
  Subject,
  //#endif
} from 'rxjs';

import { ApplicationHttpError } from '../../../../core/errors/application-http-error';
import { permissionGuard } from '../../../../core/guards/permission-guard';
//#if (IncludeLocalization)
import { provideTranslocoTesting } from '../../../../core/i18n/transloco.testing';
//#endif
//#if (OpenIddictServer)
import { FullPageNavigationService } from '../../../../core/routing/full-page-navigation-service';
//#endif
import { AuthService } from '../../../../core/services/auth-service';
import { AuthorizationService } from '../../../../core/services/authorization-service';
//#if (IncludeLocalization)
import { LanguageService } from '../../../../core/services/language-service';
//#endif
import { SecurityConfigService } from '../../../../core/services/security-config-service';
import { SessionContextService } from '../../../../core/services/session-context-service';
import { StartupService } from '../../../../core/services/startup-service';
//#if (IncludeMultiTenancy)
import { TenantContextService } from '../../../../core/services/tenant-context-service';
//#endif
//#if (TenantWorkspace)
import { WorkspaceContextService } from '../../../../core/services/workspace-context-service';
//#endif
import { renderSubmission } from '../../../../core/validation/form-submission.testing';
import { SubmitErrorStateMatcher } from '../../../../core/validation/submit-error-state-matcher';
import {
  fakeAssertion,
  REQUEST_OPTIONS,
  webAuthnError,
} from '../../../../core/webauthn/webauthn.testing';
import { PERMISSIONS } from '../../../../shared/constants/permission.constants';
//#if (ExternalLogin)
import { ExternalLoginProvidersOutputDto } from '../../dtos/account.dto';
//#endif
//#if (IncludeMultiTenancy)
import { TenantsByEmailDomainOutputDto } from '../../dtos/tenant-by-email-domain.dto';
import { TenantByHostOutputDto } from '../../dtos/tenant-by-host.dto';
//#endif
import { AccountService } from '../../services/account-service';
import { Login } from './login';

import type { Mock, MockedObject } from 'vitest';

/**
 * 登录提交路径。returnUrl 来自查询串，只接受本地绝对路径（`//host` 与含 `://` 的一律丢弃），
 * 防止登录后被送往外站。
 */
//#if (OpenIddictServer)

/** 授权端点送来的原目标：缓存请求的引用与重新认证证明原样带回。 */
const AUTHORIZE =
  '/connect/authorize?client_id=resource&request_uri=urn%3Aabc&reauthentication=proof';

/** 按钮处于忙碌态：禁用并显示加载。 */
function busy(button: Element | null): boolean {
  return (button as HTMLButtonElement).disabled && button!.querySelector('hlm-spinner') !== null;
}

/** 等一串微任务（请求回来之后的收尾）落定。 */
function settle(): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve));
}
//#endif

describe('Login', () => {
  let fixture: ComponentFixture<Login>;
  let component: Login;
  let router: Router;
  let authService: Pick<
    MockedObject<AuthService>,
    'login' | 'loadUser' | 'clearAuthData' | 'currentUser'
  >;
  let currentUser: WritableSignal<{
    twoFactorSetupRequired?: boolean;
  } | null>;
  let authorization: AuthorizationService;
  let queryParams: Record<string, string>;
  //#if (IncludeMultiTenancy)
  // 主机名探测的返回值。默认"域名不表态"，与本机开发一致；租户相关用例逐个覆盖它。
  let byHost: Observable<TenantByHostOutputDto>;
  //#endif
  //#if (ExternalLogin)
  // 部署已配置的提供商。每次读取时取当前值，重试用例在两次请求之间换掉它。
  let externalProviders: Observable<ExternalLoginProvidersOutputDto>;
  //#endif

  /** @param initialize 为 false 时只构造组件、不触发 `ngOnInit`，用于核对构造期没有副作用。 */
  async function setUp(initialize = true): Promise<void> {
    currentUser = signal<{
      twoFactorSetupRequired?: boolean;
    } | null>(null);
    authService = {
      login: vi.fn().mockName('AuthService.login'),
      loadUser: vi.fn().mockName('AuthService.loadUser'),
      clearAuthData: vi.fn().mockName('AuthService.clearAuthData'),
      currentUser: currentUser as never,
    };
    // 具体载荷与本用例无关：登录流程只关心"成功/失败"和随后的跳转。
    authService.login.mockReturnValue(of(undefined) as never);
    authService.loadUser.mockReturnValue(of(undefined) as never);

    await TestBed.configureTestingModule({
      imports: [Login],
      providers: [
        provideErrorStateMatcher(SubmitErrorStateMatcher),
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        //#if (IncludeLocalization)
        ...provideTranslocoTesting(['en', 'zh-CN']),
        provideTranslocoScope('account'),
        //#endif
        { provide: AuthService, useValue: authService },
        // 真实 permissionGuard 会先等启动流结束；登录页自身不依赖它，给个已完成的桩即可。
        { provide: StartupService, useValue: { settled: () => of(true) } },
        {
          provide: ActivatedRoute,
          useValue: { snapshot: { queryParamMap: convertToParamMap(queryParams) } },
        },
      ],
    }).compileComponents();

    // 登录成功后会建立会话上下文（拉权限 + 拉设置）来决定落地页；不打桩的话这些真实请求
    // 永远等不到响应，用例会以超时失败，而不是报出真正的断言。
    authorization = TestBed.inject(AuthorizationService);
    //#if (TenantWorkspace)
    vi.spyOn(TestBed.inject(WorkspaceContextService), 'refresh').mockResolvedValue();
    //#endif
    vi.spyOn(TestBed.inject(SessionContextService), 'establish').mockResolvedValue();
    vi.spyOn(TestBed.inject(SessionContextService), 'enter').mockImplementation(
      async (navigate) => {
        await TestBed.inject(SessionContextService).establish();
        return navigate();
      },
    );
    vi.spyOn(TestBed.inject(SessionContextService), 'clear');
    //#if (IncludeMultiTenancy)
    // 登录页构造时就会按主机名探测一次租户；不打桩的话它会挂在一个永不返回的请求上，
    // 租户区会一直停在 pending，所有与租户有关的断言都测不到真实分支。
    vi.spyOn(TestBed.inject(AccountService), 'getTenantByHost').mockImplementation(() => byHost);
    //#endif
    //#if (ExternalLogin)
    vi.spyOn(TestBed.inject(AccountService), 'getExternalLoginProviders').mockImplementation(
      () => externalProviders,
    );
    //#endif

    //#if (IncludeLocalization)
    // 与应用启动和路由解析器相同：组件创建前语言与功能词条必须已就位。
    await TestBed.inject(LanguageService).initialized;
    await TestBed.inject(LanguageService).loadScopes(['account']);
    //#endif
    fixture = TestBed.createComponent(Login);
    component = fixture.componentInstance;
    router = TestBed.inject(Router);

    vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
    vi.spyOn(router, 'navigate').mockResolvedValue(true);

    if (!initialize) {
      return;
    }
    fixture.detectChanges();
    //#if (IncludeLocalization)
    // 登录页初始化时清理旧主体，等待这次退回设备语言后再测试用户切换。
    await TestBed.inject(LanguageService).setDeviceLang('en');
    //#endif
  }

  function fillValidCredentials(): void {
    component.loginForm.usernameOrEmail().value.set('admin');
    component.loginForm.password().value.set('Admin@123456');
  }

  beforeEach(() => {
    queryParams = {};
    //#if (IncludeMultiTenancy)
    byHost = of({ decision: 'undecided' as const });
    localStorage.clear();
    //#endif
    //#if (ExternalLogin)
    externalProviders = of({ providers: ['github', 'google'] });
    //#endif
  });
  //#if (IncludeMultiTenancy)
  afterEach(() => localStorage.clear());
  //#endif

  it('sends the longer session selection only after the checkbox is checked', async () => {
    await setUp();
    TestBed.tick();
    TestBed.inject(HttpTestingController)
      .match('/api/v1/auth/security-config')
      .forEach((request) => request.flush({ allowKeepSignedIn: true }));
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    const checkbox = host.querySelector<HTMLElement>('button#login-keep-signed-in')!;
    const forgotLink = host.querySelector('[data-testid="forgot-password"]')!;
    const checkboxField = checkbox.closest('[data-slot="field"]')!;
    expect(checkboxField.nextElementSibling).toBe(forgotLink);
    expect(checkbox.getAttribute('aria-checked')).toBe('false');
    checkbox.click();
    fixture.detectChanges();
    fillValidCredentials();
    await component.onSubmit();

    expect(authService.login).toHaveBeenCalledWith({
      usernameOrEmail: 'admin',
      password: 'Admin@123456',
      keepSignedIn: true,
    });
  });

  it('hides the longer session choice when the tenant disables it', async () => {
    await setUp();
    TestBed.tick();
    TestBed.inject(HttpTestingController)
      .match('/api/v1/auth/security-config')
      .forEach((request) => request.flush({ allowKeepSignedIn: false }));
    fixture.detectChanges();

    expect(
      (fixture.nativeElement as HTMLElement).querySelector('#login-keep-signed-in'),
    ).toBeNull();
  });

  // 每次进入登录页都取当前注册策略：管理员可能在上次读取之后重新开放了注册
  it('reads the registration policy again each time the page is entered', async () => {
    await setUp();
    const http = TestBed.inject(HttpTestingController);
    TestBed.tick();
    http
      .match('/api/v1/auth/security-config')
      .forEach((request) => request.flush({ registrationEnabled: false }));
    expect(TestBed.inject(SecurityConfigService).registrationOpen()).toBe(false);

    fixture.destroy();
    TestBed.createComponent(Login);
    TestBed.tick();

    expect(http.match('/api/v1/auth/security-config')).toHaveLength(1);
  });

  it('clears the previous subject on init rather than on construction, exactly once', async () => {
    await setUp(false);
    expect(TestBed.inject(SessionContextService).clear).not.toHaveBeenCalled();
    expect(authService.clearAuthData).not.toHaveBeenCalled();

    fixture.detectChanges();
    fixture.detectChanges();

    expect(TestBed.inject(SessionContextService).clear).toHaveBeenCalledOnce();
    expect(authService.clearAuthData).toHaveBeenCalledOnce();
  });

  it('keeps the existing context and displays credentials when reauthentication is required', async () => {
    queryParams = { reauthenticate: 'true' };
    await setUp();
    currentUser.set({});
    fixture.detectChanges();
    expect(TestBed.inject(SessionContextService).clear).not.toHaveBeenCalled();
    expect(
      (fixture.nativeElement as HTMLElement).querySelector('input[type="password"]'),
    ).not.toBeNull();
    fillValidCredentials();
    await component.onSubmit();
    expect(authService.login).toHaveBeenCalled();
    expect(TestBed.inject(SessionContextService).clear).toHaveBeenCalledOnce();
    expect(TestBed.inject(SessionContextService).establish).toHaveBeenCalledOnce();
  });

  it('keeps the existing context when reauthentication credentials fail', async () => {
    queryParams = { reauthenticate: 'true' };
    await setUp();
    currentUser.set({});
    authService.login.mockReturnValue(throwError(() => ({ status: 401 })));
    fillValidCredentials();
    await component.onSubmit();
    expect(TestBed.inject(SessionContextService).clear).not.toHaveBeenCalled();
    expect(TestBed.inject(SessionContextService).establish).not.toHaveBeenCalled();
    expect(currentUser()).not.toBeNull();
  });

  /** b 在文档顺序上位于 a 之后。 */
  function follows(a: Element, b: Element): boolean {
    return (a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING) !== 0;
  }

  // 找回入口紧跟口令框、在登录按钮之前；填的是邮箱时经导航状态带过去，地址栏里不留邮箱
  it('links to password recovery after the password and carries an entered email', async () => {
    await setUp();
    const host = fixture.nativeElement as HTMLElement;
    const link = host.querySelector<HTMLAnchorElement>('[data-testid="forgot-password"]')!;

    expect(link.getAttribute('href')).toBe('/auth/forgot-password');
    expect(follows(host.querySelector('#password')!, link)).toBe(true);
    expect(follows(link, host.querySelector('button[type="submit"]')!)).toBe(true);

    component.loginForm.usernameOrEmail().value.set('someone@example.test');
    fixture.detectChanges();
    link.click();
    expect(router.navigateByUrl).toHaveBeenLastCalledWith(
      expect.anything(),
      expect.objectContaining({ state: { email: 'someone@example.test' } }),
    );

    component.loginForm.usernameOrEmail().value.set('admin');
    fixture.detectChanges();
    link.click();
    expect(router.navigateByUrl).toHaveBeenLastCalledWith(
      expect.anything(),
      expect.objectContaining({ state: {} }),
    );
  });
  //#if (IncludeMultiTenancy || ExternalLogin)

  // 租户先于凭据（它决定凭据在哪里校验）；外部登录是替代路径，放在登录按钮之后
  it('puts the tenant before the credentials and external sign-in after the submit button', async () => {
    await setUp();
    await fixture.whenStable();
    fixture.detectChanges();
    const host = fixture.nativeElement as HTMLElement;
    //#if (IncludeMultiTenancy)

    expect(
      follows(
        host.querySelector('[data-testid="tenant-row"]')!,
        host.querySelector('#usernameOrEmail')!,
      ),
    ).toBe(true);
    //#endif
    //#if (ExternalLogin)
    const divider = host.querySelector('[data-testid="external-divider"]')!;

    expect(follows(host.querySelector('button[type="submit"]')!, divider)).toBe(true);
    expect(follows(divider, host.querySelector('[data-testid="external-login-github"]')!)).toBe(
      true,
    );
    //#endif
  });
  //#endif

  // 注册是次要入口：排在登录与外部登录之后，提示语与链接之间不多出空白；关闭自助注册时不给入口
  it('puts the sign-up prompt last and hides it when self sign-up is closed', async () => {
    await setUp();
    await fixture.whenStable();
    fixture.detectChanges();
    const host = fixture.nativeElement as HTMLElement;
    const prompt = host.querySelector('[data-testid="register-prompt"]')!;

    //#if (IncludeLocalization)
    // 测试不加载词条，显示的是键：两键直接相连即模板里没有多出的空白
    expect(prompt.textContent!.trim()).toBe('account.login.noAccountaccount.login.registerNow');
    //#else
    expect(prompt.textContent!.trim()).toBe("Don't have an account? Sign up");
    //#endif
    expect(prompt.querySelector('a')!.getAttribute('href')).toBe('/auth/register');
    expect(follows(host.querySelector('button[type="submit"]')!, prompt)).toBe(true);
    //#if (ExternalLogin)
    expect(follows(host.querySelector('[data-testid="external-login-github"]')!, prompt)).toBe(
      true,
    );
    //#endif

    TestBed.inject(HttpTestingController)
      .match('/api/v1/auth/security-config')
      .forEach((request) => request.flush({ registrationEnabled: false }));
    fixture.detectChanges();

    expect(host.querySelector('[data-testid="register-prompt"]')).toBeNull();
  });

  /** 页面上显示出来的校验提示（未显示的 hlm-field-error 不渲染内容）。 */
  function shownErrors(): string[] {
    return Array.from((fixture.nativeElement as HTMLElement).querySelectorAll('hlm-field-error'))
      .map((element) => element.textContent!.trim())
      .filter((text) => text.length > 0);
  }

  //#if (IncludeLocalization)
  /** 校验提示按错误类型取词条（`validation.<kind>`），参数来自校验器的错误对象，切换语言后随之更新。 */
  it('shows validation errors by kind, with their parameters, in the active language', async () => {
    vi.spyOn(navigator, 'languages', 'get').mockReturnValue(['en']);
    await setUp();
    const transloco = TestBed.inject(TranslocoService);
    transloco.setTranslation(
      { validation: { required: 'Required', minLength: 'At least {{minLength}}' } },
      'en',
    );
    transloco.setTranslation(
      { validation: { required: '必填', minLength: '至少 {{minLength}} 位' } },
      'zh-CN',
    );
    component.loginForm.usernameOrEmail().value.set('ab');
    await component.onSubmit();
    await fixture.whenStable();

    expect(shownErrors()).toEqual(['At least 3', 'Required']);

    transloco.setActiveLang('zh-CN');
    await fixture.whenStable();

    expect(shownErrors()).toEqual(['至少 3 位', '必填']);
  });

  // 标签与按钮文案经模板结构指令的 t 取得：切换语言后已渲染的表单要换成新语言。
  // 防不住"文案改回组件里的 translate()"——那一条由 setting-section.spec 钉住。
  it('re-renders form labels and the submit button when the language changes', async () => {
    await setUp();
    const transloco = TestBed.inject(TranslocoService);
    transloco.setTranslation({ login: { password: '密码', submit: '登录' } }, 'account/zh-CN');
    const host = fixture.nativeElement as HTMLElement;
    const passwordLabel = () => host.querySelector('label[for="password"]')!.textContent!.trim();
    const submitText = () => host.querySelector('button[type="submit"]')!.textContent!.trim();
    expect(passwordLabel()).toBe('account.login.password');
    expect(submitText()).toBe('account.login.submit');

    transloco.setActiveLang('zh-CN');
    await fixture.whenStable();

    expect(passwordLabel()).toBe('密码');
    expect(submitText()).toBe('登录');
  });

  //#else
  // 不含本地化时提示来自内置英文表（english-text.ts），参数同样取自校验器给出的错误对象
  it('shows validation errors by kind from the built-in English table', async () => {
    await setUp();
    component.loginForm.usernameOrEmail().value.set('ab');
    await component.onSubmit();
    await fixture.whenStable();

    expect(shownErrors()).toEqual(['Must be at least 3 characters.', 'This field is required.']);
  });

  //#endif
  it('waits until login is attempted before showing field errors and clears corrections immediately', async () => {
    await setUp();
    const input = (fixture.nativeElement as HTMLElement).querySelector<HTMLInputElement>(
      '#usernameOrEmail',
    )!;
    input.focus();
    input.blur();
    await fixture.whenStable();
    expect(shownErrors()).toEqual([]);
    await renderSubmission(fixture, () => component.onSubmit());
    expect(shownErrors().length).toBeGreaterThan(0);
    input.value = 'valid_name';
    input.dispatchEvent(new Event('input', { bubbles: true }));
    await fixture.whenStable();
    expect(input.getAttribute('aria-invalid')).not.toBe('true');
    expect(authService.login).not.toHaveBeenCalled();
  });

  it('does not send a login request when the form is invalid', async () => {
    await setUp();

    // 空表单直接提交：应停在原地并标记为已触碰，让校验信息显示出来。
    await component.onSubmit();

    expect(authService.login).not.toHaveBeenCalled();
    expect(component.loginForm().touched()).toBe(true);
    expect(component.isLoading()).toBe(false);
  });

  // 密码管理器按 autocomplete 取用与保存凭据：缺了它，已保存的账号口令填不进来
  it('marks the credential fields for password managers and passkey autofill', async () => {
    await setUp();
    const host = fixture.nativeElement as HTMLElement;

    expect(host.querySelector('#usernameOrEmail')?.getAttribute('autocomplete')).toBe(
      'username webauthn',
    );
    expect(host.querySelector('#password')?.getAttribute('autocomplete')).toBe('current-password');
  });

  it('keeps the login shell visible and does not show success when navigation is cancelled', async () => {
    await setUp();
    fillValidCredentials();
    vi.spyOn(toast, 'success').mockReturnValue('');
    vi.mocked(router.navigate).mockResolvedValue(false);
    vi.mocked(router.navigateByUrl).mockResolvedValue(false);
    await component.onSubmit();
    fixture.detectChanges();
    const host = fixture.nativeElement as HTMLElement;
    expect(host.querySelector('app-auth-shell')).not.toBeNull();
    expect(host.querySelector('[inert], .invisible, [data-auth-transition]')).toBeNull();
    expect(toast.success).not.toHaveBeenCalled();
    expect(component.isLoading()).toBe(false);
  });

  it.each(['clear', 'loadUser', 'establish', 'navigate'])(
    'restores the shell after %s throws',
    async (step) => {
      await setUp();
      fillValidCredentials();
      vi.spyOn(toast, 'error').mockReturnValue('');
      const error = new Error('Preparation failed');
      const session = TestBed.inject(SessionContextService);
      if (step === 'clear')
        vi.mocked(session.clear).mockImplementation(() => {
          throw error;
        });
      if (step === 'loadUser') authService.loadUser.mockReturnValue(throwError(() => error));
      if (step === 'establish') vi.mocked(session.establish).mockRejectedValue(error);
      if (step === 'navigate') {
        vi.mocked(router.navigate).mockRejectedValue(error);
        vi.mocked(router.navigateByUrl).mockRejectedValue(error);
      }
      await component.onSubmit();
      fixture.detectChanges();
      expect((fixture.nativeElement as HTMLElement).querySelector('[inert]')).toBeNull();
      expect(
        (fixture.nativeElement as HTMLElement).querySelector('[data-auth-transition]'),
      ).toBeNull();
      expect(component.isLoading()).toBe(false);
      expect(toast.error).toHaveBeenCalled();
    },
  );

  it('navigates to a safe local returnUrl after a successful login', async () => {
    queryParams = { returnUrl: '/platform/users' };
    await setUp();
    fillValidCredentials();

    await component.onSubmit();

    expect(authService.login).toHaveBeenCalled();
    expect(router.navigateByUrl).toHaveBeenCalledWith('/platform/users');
    // SPA 内跳转后登录页随路由销毁；导航被守卫取消时人还在这里，按钮不能一直转
    expect(component.isLoading()).toBe(false);
  });

  // 还要第二步：服务端只写了临时 Cookie，第二步在独立页面完成；原目标随之带过去，不读当前用户
  it('goes to the second step page with the return address when two-factor is required', async () => {
    queryParams = { returnUrl: '/platform/users?offset=20' };
    await setUp();
    authService.login.mockReturnValue(of({ requiresTwoFactor: true }) as never);
    fillValidCredentials();

    await component.onSubmit();

    expect(navigatedUrls()).toEqual([
      '/auth/two-factor?returnUrl=%2Fplatform%2Fusers%3Foffset%3D20',
    ]);
    expect(authService.loadUser).not.toHaveBeenCalled();
    expect(TestBed.inject(SessionContextService).establish).not.toHaveBeenCalled();
  });

  it('sends a restricted session (organization requires two-factor) straight to the setup page without establishing session context', async () => {
    queryParams = { returnUrl: '/platform/users?offset=20' };
    await setUp();
    authService.loadUser.mockImplementation(() => {
      currentUser.set({ twoFactorSetupRequired: true });
      return of(undefined) as never;
    });
    fillValidCredentials();

    await component.onSubmit();

    // 原目标随之带去设置页，设置完成后回到那里
    expect(navigatedUrls()).toEqual([
      '/auth/two-factor-setup?returnUrl=%2Fplatform%2Fusers%3Foffset%3D20',
    ]);
    expect(router.navigate).not.toHaveBeenCalled();
    expect(TestBed.inject(SessionContextService).establish).not.toHaveBeenCalled();
  });
  //#if (OpenIddictServer)

  // 授权端点把未登录的授权请求送来这里：登录后整页回到它，原样保留缓存请求的引用与证明
  it('returns to an authorization request with a full page load after signing in', async () => {
    queryParams = { returnUrl: AUTHORIZE };
    await setUp();
    const leave = vi
      .spyOn(TestBed.inject(FullPageNavigationService), 'replace')
      .mockImplementation(() => undefined);
    fillValidCredentials();

    await component.onSubmit();

    expect(leave).toHaveBeenCalledExactlyOnceWith(AUTHORIZE);
    expect(router.navigateByUrl).not.toHaveBeenCalled();
  });

  // 整页离开前不改界面：授权端点会重新校验会话、证明与首绑要求，资源应用启动时自建上下文。
  // 这里再读当前用户、应用账户偏好或弹成功提示，即将离开的页面会先闪一下；按钮转到页面离开为止
  it('leaves for an authorization request without changing the page it is leaving', async () => {
    queryParams = { returnUrl: AUTHORIZE };
    await setUp();
    vi.spyOn(TestBed.inject(FullPageNavigationService), 'replace').mockImplementation(
      () => undefined,
    );
    const success = vi.spyOn(toast, 'success').mockImplementation(() => '');
    fillValidCredentials();

    await component.onSubmit();
    fixture.detectChanges();

    expect(authService.loadUser).not.toHaveBeenCalled();
    expect(TestBed.inject(SessionContextService).establish).not.toHaveBeenCalled();
    expect(success).not.toHaveBeenCalled();
    expect(
      busy((fixture.nativeElement as HTMLElement).querySelector('button[type="submit"]')),
    ).toBe(true);
  });

  it('restores the form when the full page load cannot start', async () => {
    queryParams = { returnUrl: AUTHORIZE };
    await setUp();
    vi.spyOn(TestBed.inject(FullPageNavigationService), 'replace').mockImplementation(() => {
      throw new Error('navigation blocked');
    });
    const error = vi.spyOn(toast, 'error').mockImplementation(() => '');
    fillValidCredentials();

    await component.onSubmit();

    expect(error).toHaveBeenCalledOnce();
    expect(component.isLoading()).toBe(false);
  });
  //#endif

  /** 经 navigateByUrl 发出的导航，按地址栏形式读出（UrlTree 与字符串一视同仁）。 */
  function navigatedUrls(): string[] {
    return vi
      .mocked(router.navigateByUrl)
      .mock.calls.map(([url]) => (typeof url === 'string' ? url : router.serializeUrl(url)));
  }

  for (const hostile of [
    '//evil.example.com',
    'https://evil.example.com',
    'javascript://evil',
    '/\\evil.example.com',
  ]) {
    it(`discards an off-site returnUrl: ${hostile}`, async () => {
      queryParams = { returnUrl: hostile };
      await setUp();
      fillValidCredentials();

      await component.onSubmit();

      // 登录成功后被送到外站，是钓鱼链接最省事的一种玩法。
      //#if (TenantWorkspace)
      expect(navigatedUrls()).toEqual(['/platform']);
      //#else
      expect(router.navigateByUrl).not.toHaveBeenCalled();
      expect(router.navigate).toHaveBeenCalled();
      //#endif
    });
  }

  it('shows only the failure toast, not the success toast, when establishing the session fails', async () => {
    await setUp();
    fillValidCredentials();
    (TestBed.inject(SessionContextService).establish as Mock).mockRejectedValue(
      new Error('settings unavailable'),
    );
    // toast 是模块级单例对象，组件与此处引用同一个，改它的方法组件立刻看得见。
    const success = vi.spyOn(toast, 'success').mockImplementation(() => '');
    const error = vi.spyOn(toast, 'error').mockImplementation(() => '');

    await component.onSubmit();

    // 先弹「登录成功」再弹「登录失败」的话，用户看到的是两条互相打脸的提示，
    // 而人还停在登录页——提示必须等会话真的建立完再发。
    expect(success).not.toHaveBeenCalled();
    expect(error).toHaveBeenCalled();
    expect(router.navigate).not.toHaveBeenCalled();
    expect(router.navigateByUrl).not.toHaveBeenCalled();
  });

  it('does not navigate and resets the loading state when login fails', async () => {
    await setUp();
    fillValidCredentials();
    authService.login.mockReturnValue(throwError(() => new Error('bad credentials')));

    await component.onSubmit();

    expect(router.navigate).not.toHaveBeenCalled();
    expect(router.navigateByUrl).not.toHaveBeenCalled();

    // 加载状态卡住的话，按钮会一直转，用户只能刷新页面。
    expect(component.isLoading()).toBe(false);
  });

  // 凭据被拒：服务端给出的原因显示在"登录"按钮上方，不弹 toast；改动任一输入即消失
  it('shows a rejected sign-in above the button and clears it when an input changes', async () => {
    await setUp();
    fillValidCredentials();
    const error = vi.spyOn(toast, 'error').mockImplementation(() => '');
    authService.login.mockReturnValue(
      throwError(() =>
        ApplicationHttpError.from(
          new HttpErrorResponse({
            status: 401,
            error: { code: 'Auth:InvalidCredentials', detail: 'Incorrect username or password.' },
          }),
        ),
      ),
    );

    await component.onSubmit();
    fixture.detectChanges();

    const host = fixture.nativeElement as HTMLElement;
    const alert = host.querySelector<HTMLElement>('[data-testid="login-error"]');
    expect(alert?.textContent?.trim()).toBe('Incorrect username or password.');
    expect(alert?.getAttribute('role')).toBe('alert');
    const submit = host.querySelector('button[type="submit"]')!;
    expect(alert!.compareDocumentPosition(submit) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(error).not.toHaveBeenCalled();

    const password = host.querySelector<HTMLInputElement>('#password')!;
    password.value = 'Admin@1234567';
    password.dispatchEvent(new Event('input', { bubbles: true }));
    fixture.detectChanges();

    expect(host.querySelector('[data-testid="login-error"]')).toBeNull();
  });
  //#if (IncludeMultiTenancy)

  // 租户区在表单之外：换了租户，上一个租户下的拒绝原因不再对应当前上下文
  it('drops the previous rejection once the tenant is switched', async () => {
    await setUp();
    await fixture.whenStable();
    fillValidCredentials();
    authService.login.mockReturnValue(
      throwError(() =>
        ApplicationHttpError.from(
          new HttpErrorResponse({
            status: 401,
            error: { code: 'Auth:InvalidCredentials', detail: 'Incorrect username or password.' },
          }),
        ),
      ),
    );
    await component.onSubmit();
    fixture.detectChanges();
    const host = fixture.nativeElement as HTMLElement;
    expect(host.querySelector('[data-testid="login-error"]')).not.toBeNull();

    component.tenantName.set('acme');
    await component.applyTenantInput();
    fixture.detectChanges();

    expect(host.querySelector('[data-testid="login-error"]')).toBeNull();
  });
  //#endif

  // 不是 Problem Details 的 4xx（网关页、限流页）说不出填写哪里有问题：与故障一样用 toast，不当作凭据被拒
  it('keeps a 4xx without problem details in a toast', async () => {
    await setUp();
    fillValidCredentials();
    const error = vi.spyOn(toast, 'error').mockImplementation(() => '');
    authService.login.mockReturnValue(
      throwError(() =>
        ApplicationHttpError.from(
          new HttpErrorResponse({ status: 429, error: '<html>Too Many Requests</html>' }),
          { method: 'POST' },
        ),
      ),
    );

    await component.onSubmit();
    fixture.detectChanges();

    expect(error).toHaveBeenCalledOnce();
    expect(
      (fixture.nativeElement as HTMLElement).querySelector('[data-testid="login-error"]'),
    ).toBeNull();
  });

  // 连不上服务器这类全局问题仍用 toast，不占表单里的位置
  it('keeps network failures in a toast', async () => {
    await setUp();
    fillValidCredentials();
    const error = vi.spyOn(toast, 'error').mockImplementation(() => '');
    authService.login.mockReturnValue(
      throwError(() => ApplicationHttpError.from(new HttpErrorResponse({ status: 0 }))),
    );

    await component.onSubmit();
    fixture.detectChanges();

    expect(error).toHaveBeenCalledOnce();
    expect(
      (fixture.nativeElement as HTMLElement).querySelector('[data-testid="login-error"]'),
    ).toBeNull();
  });

  it('loads permissions before navigating when logging in to a protected returnUrl', async () => {
    queryParams = { returnUrl: '/protected' };
    await setUp();
    fillValidCredentials();

    // 用真实 Router 与 permissionGuard 跑完整条路：会话上下文须在跳转前建立，
    // 否则 guard 在空权限下把深链登录踢到 403。
    vi.mocked(router.navigateByUrl).mockRestore();
    (TestBed.inject(SessionContextService).establish as Mock).mockImplementation(async () => {
      authorization.setPermissions({
        permissions: [PERMISSIONS.users.default],
        isSuperAdmin: false,
        versionToken: 'r1',
      });
    });

    router.resetConfig([
      {
        path: 'protected',
        canActivate: [permissionGuard],
        data: { permission: PERMISSIONS.users.default },
        children: [],
      },
      { path: 'forbidden', children: [] },
    ]);

    await component.onSubmit();

    expect(router.url).toBe('/protected');
  });

  //#if (!TenantWorkspace)
  it('chooses the landing page by permissions rather than by role name or super-admin flag', async () => {
    await setUp();
    fillValidCredentials();

    // 用真实的 setPermissions 造状态而不打桩 canAccessPlatform，才能验证判据是权限而非角色；
    // 权限在 establish 时加载（凭据通过后旧主体先被清空）。
    const establish = TestBed.inject(SessionContextService).establish as Mock;
    establish.mockImplementation(async () => {
      authorization.setPermissions({ permissions: [], isSuperAdmin: true, versionToken: 'r1' });
    });

    await component.onSubmit();
    expect(router.navigate).toHaveBeenCalledWith(['/workspace']);

    (router.navigate as Mock).mockClear();
    establish.mockImplementation(async () => {
      authorization.setPermissions({
        permissions: [PERMISSIONS.users.default],
        isSuperAdmin: false,
        versionToken: 'r2',
      });
    });

    await component.onSubmit();
    expect(router.navigate).toHaveBeenCalledWith(['/platform']);
  });
  //#endif
  //#if (IncludeMultiTenancy)
  /** 主机名定案的三档结果；宿主定案与域名不表态必须分开，否则宿主域上残留上次记住的租户。 */
  describe('tenant resolution by host name', () => {
    // 匿名 by-host 只回租户名：回 id / 展示名 / 启用状态都会泄露"这个租户存在"
    const domainTenant = { name: 'acme' };

    /** 造出"上次记住的租户"：直接写存储，因为探测在组件构造时就跑。 */
    function rememberTenant(): void {
      localStorage.setItem('app.tenant', JSON.stringify({ key: 'remembered' }));
    }

    it('host name points to a tenant: pins that tenant and disallows manual selection', async () => {
      byHost = of({ decision: 'tenant' as const, tenant: domainTenant });
      await setUp();

      expect(TestBed.inject(TenantContextService).current()?.key).toBe('acme');
      expect(component.tenantLocked()).toBe(true);
      expect(component.tenantSelectionBlocked()).toBe(true);
    });

    it('host name resolves to the host: clears the remembered tenant and disallows selection', async () => {
      byHost = of({ decision: 'host' as const });
      rememberTenant();
      await setUp();

      expect(TestBed.inject(TenantContextService).current()).toBeNull();
      expect(localStorage.getItem('app.tenant')).toBeNull();
      expect(component.tenantLocked()).toBe(true);
    });

    it('host name is undecided: keeps the remembered tenant and still allows manual selection', async () => {
      byHost = of({ decision: 'undecided' as const });
      rememberTenant();
      await setUp();

      expect(TestBed.inject(TenantContextService).current()?.key).toBe('remembered');
      expect(component.tenantLocked()).toBe(false);
      expect(component.tenantSelectionBlocked()).toBe(false);
    });

    // 域名指向的租户不在库里（或已停用）：这个部署当前用不了。
    // 不能退回"让用户自己挑一个"——挑了也会被域名覆盖。
    it('tenant from the host name is unavailable: clears it, stays locked, and shows a message', async () => {
      byHost = of({ decision: 'tenant' as const });
      await setUp();

      expect(TestBed.inject(TenantContextService).current()).toBeNull();
      expect(component.tenantLocked()).toBe(true);
      expect(component.tenantError()).toBeTruthy();
    });

    /** 探测失败不等于域名不表态：租户解析不了（404）或后端不可达时，不开放手选也不放行登录。 */
    it('probe failure is not treated as undecided: blocks manual selection and login and explains why', async () => {
      byHost = throwError(() => new Error('offline'));
      await setUp();
      fillValidCredentials();

      expect(component.hostProbe()).toBe('failed');
      expect(component.tenantSelectionBlocked()).toBe(true);
      expect(component.tenantError()).toBeTruthy();

      // 清除也算一次手动改租户：同样不放行，否则用户能在"不知道域名会怎么解析"时
      // 把上下文改成宿主，然后带着它去登录。
      TestBed.inject(TenantContextService).set(domainTenant.name);
      component.clearTenant();
      expect(TestBed.inject(TenantContextService).current()?.key).toBe('acme');

      await component.onSubmit();

      expect(authService.login).not.toHaveBeenCalled();
    });

    // 挡住之后必须给一条出路：瞬时故障不该让人只剩"刷新整页"，尤其表单可能已经填好。
    it('can retry after a probe failure and recovers once the retry gets a decision', async () => {
      byHost = throwError(() => new Error('offline'));
      await setUp();
      expect(component.authBlocked()).toBe(true);

      byHost = of({ decision: 'undecided' as const });
      await component.retryHostProbe();

      expect(component.hostProbe()).toBe('undecided');
      expect(component.authBlocked()).toBe(false);
      expect(component.tenantError()).toBeNull();
      expect(component.tenantSelectionBlocked()).toBe(false);
    });

    /** 探测未回来时不发认证请求：请求会落到域名对应的上下文，与界面显示的租户不一致。 */
    it('does not send an authentication request while the probe is pending', async () => {
      byHost = new Observable<TenantByHostOutputDto>(() => undefined);
      await setUp();
      fillValidCredentials();

      expect(component.authBlocked()).toBe(true);

      await component.onSubmit();

      expect(authService.login).not.toHaveBeenCalled();
    });

    // 反向的一条：域名已定案时禁止**选择**，但恰恰应该放行登录。
    // 把两件事共用一个条件，就会把子域名部署的登录整个挡死。
    it('blocks selection but still allows login when the host name is decided', async () => {
      byHost = of({ decision: 'tenant' as const, tenant: domainTenant });
      await setUp();
      fillValidCredentials();

      expect(component.tenantSelectionBlocked()).toBe(true);
      expect(component.authBlocked()).toBe(false);

      await component.onSubmit();

      expect(authService.login).toHaveBeenCalled();
    });
    //#if (ExternalLogin)

    it('passes the authorization return address to external login navigation', async () => {
      queryParams = { returnUrl: '/connect/authorize?client_id=resource&state=original' };
      await setUp();
      vi.spyOn(console, 'error').mockReturnValue(undefined);
      const externalLogin = vi
        .spyOn(TestBed.inject(AccountService), 'getExternalLoginUrl')
        .mockImplementation(() => {
          // 停在整页导航前，验证真实组件传给导航地址构造器的参数。
          throw new Error('Stop before browser navigation');
        });
      // 主机名探测在首帧之后才回来：重新渲染一次，按钮才从等待态解除禁用
      fixture.detectChanges();
      (fixture.nativeElement as HTMLElement)
        .querySelector<HTMLButtonElement>('[data-testid="external-login-google"]')!
        .click();
      expect(externalLogin).toHaveBeenCalledWith('google', queryParams['returnUrl']);
    });

    // 第三方登录走的是同一条约束：回调最终也落在按主机名解析出的那个上下文里。
    it('does not start external login while the probe is pending', async () => {
      byHost = new Observable<TenantByHostOutputDto>(() => undefined);
      await setUp();
      const externalLogin = vi
        .spyOn(TestBed.inject(AccountService), 'getExternalLoginUrl')
        .mockReturnValue('/api/v1/external-auth/github/challenge');

      const github = (fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>(
        '[data-testid="external-login-github"]',
      )!;
      expect(github.disabled).toBe(true);
      github.click();

      expect(externalLogin).not.toHaveBeenCalled();
    });
    //#endif

    // 探测未回来时不接受手选：它一回来就会覆盖上下文，此时选的会被无声换掉。
    it('disables the tenant area and ignores manual selection while the probe is pending', async () => {
      byHost = new Observable<TenantByHostOutputDto>(() => undefined);
      await setUp();

      expect(component.tenantSelectionBlocked()).toBe(true);

      component.tenantName.set('acme');
      await component.onConfirmTenant();

      expect(TestBed.inject(TenantContextService).current()).toBeNull();
    });

    // 记住的应是上次成功进入的租户：选错后凭据被拒，下次打开仍预选原来那个
    it('remembers a manually selected tenant only after the credentials are accepted', async () => {
      byHost = of({ decision: 'undecided' as const });
      rememberTenant();
      await setUp();
      component.tenantName.set('acme');
      await component.onConfirmTenant();

      authService.login.mockReturnValue(throwError(() => new Error('bad credentials')));
      fillValidCredentials();
      await component.onSubmit();
      expect(TestBed.inject(TenantContextService).current()?.key).toBe('acme');
      expect(localStorage.getItem('app.tenant')).toContain('remembered');

      authService.login.mockReturnValue(of({ requiresTwoFactor: true }) as never);
      await component.onSubmit();
      expect(localStorage.getItem('app.tenant')).toContain('acme');
    });

    it('forgets the remembered tenant once the credentials are accepted on the host', async () => {
      byHost = of({ decision: 'undecided' as const });
      rememberTenant();
      await setUp();
      component.clearTenant();
      expect(localStorage.getItem('app.tenant')).toContain('remembered');

      fillValidCredentials();
      await component.onSubmit();

      expect(localStorage.getItem('app.tenant')).toBeNull();
    });

    // 口令请求按发起时的租户发出：在途期间不接受改租户，记住的、第二步带的都是它
    it('keeps the tenant the password was sent under until the response arrives', async () => {
      byHost = of({ decision: 'undecided' as const });
      await setUp();
      const tenantContext = TestBed.inject(TenantContextService);
      const host = fixture.nativeElement as HTMLElement;
      component.tenantName.set('acme');
      await component.onConfirmTenant();
      let respond!: () => void;
      authService.login.mockReturnValue(
        new Observable((subscriber) => {
          respond = () => {
            subscriber.next({ requiresTwoFactor: true });
            subscriber.complete();
          };
        }) as never,
      );
      fillValidCredentials();
      const submitted = component.onSubmit();
      await vi.waitFor(() => expect(authService.login).toHaveBeenCalled());
      fixture.detectChanges();

      expect(host.querySelector<HTMLButtonElement>('[data-testid="tenant-switch"]')!.disabled).toBe(
        true,
      );
      component.tenantEditing.set(true);
      fixture.detectChanges();
      expect(host.querySelector<HTMLInputElement>('#tenantName')!.disabled).toBe(true);
      component.tenantName.set('other');
      await component.applyTenantInput();
      await component.onConfirmTenant();
      component.clearTenant();
      expect(tenantContext.current()?.key).toBe('acme');

      respond();
      await submitted;

      expect(localStorage.getItem('app.tenant')).toContain('acme');
      expect(router.navigateByUrl).toHaveBeenCalled();
    });

    // 在途时离开登录页再回来改租户：旧响应不再收尾，不写入新页面的租户、不导航到第二步
    it('ignores a password response that arrives after the page was left', async () => {
      byHost = of({ decision: 'undecided' as const });
      await setUp();
      component.tenantName.set('acme');
      await component.onConfirmTenant();
      let respond!: () => void;
      authService.login.mockReturnValue(
        new Observable((subscriber) => {
          respond = () => {
            subscriber.next({ requiresTwoFactor: true });
            subscriber.complete();
          };
        }) as never,
      );
      fillValidCredentials();
      const submitted = component.onSubmit();
      await vi.waitFor(() => expect(authService.login).toHaveBeenCalled());

      fixture.destroy();
      TestBed.inject(TenantContextService).set('other');
      respond();
      await submitted;

      expect(localStorage.getItem('app.tenant')).toBeNull();
      expect(router.navigateByUrl).not.toHaveBeenCalled();
    });

    // 「切换租户」展开的输入框：填名称切到该租户，留空回到宿主，应用后收起
    it('switches to the typed tenant and back to the host when left empty', async () => {
      byHost = of({ decision: 'undecided' as const });
      await setUp();
      const tenantContext = TestBed.inject(TenantContextService);

      component.tenantEditing.set(true);
      component.tenantName.set('acme');
      await component.applyTenantInput();
      expect(tenantContext.current()?.key).toBe('acme');
      expect(component.tenantEditing()).toBe(false);

      component.tenantEditing.set(true);
      component.tenantName.set('  ');
      await component.applyTenantInput();
      expect(tenantContext.current()).toBeNull();
    });
  });

  /** 按登录邮箱域名推荐租户：只是推荐，命中 1 个自动选中，多个让本人选，0 个或失败不动当前租户。 */
  describe('tenant suggestion by email domain', () => {
    let findTenants: Mock;
    let lookups: Map<string, Subject<TenantsByEmailDomainOutputDto>>;

    async function setUpLookup(): Promise<void> {
      await setUp();
      lookups = new Map();
      findTenants = vi
        .spyOn(TestBed.inject(AccountService), 'findTenantsByEmailDomain')
        .mockImplementation((domain: string) => {
          const subject = new Subject<TenantsByEmailDomainOutputDto>();
          lookups.set(domain, subject);
          return subject;
        }) as unknown as Mock;
      fixture.detectChanges();
    }

    async function answer(domain: string, tenants: string[]): Promise<void> {
      const subject = lookups.get(domain)!;
      subject.next({
        tenants: tenants.map((name) => ({ name, displayName: name.toUpperCase() })),
      });
      subject.complete();
      await fixture.whenStable();
      fixture.detectChanges();
    }

    const host = () => fixture.nativeElement as HTMLElement;
    const username = () => host().querySelector<HTMLInputElement>('#usernameOrEmail')!;
    const tenantRow = () => host().querySelector('[data-testid="tenant-row"]')!.textContent!;
    const picker = () => host().querySelector('[data-testid="tenant-choice"]');

    /** 在用户名框里输入后离开它（真实的焦点移动触发失焦）。 */
    async function typeUsernameAndLeave(value: string): Promise<void> {
      const input = username();
      input.focus();
      input.value = value;
      input.dispatchEvent(new Event('input'));
      host().querySelector<HTMLInputElement>('#password')!.focus();
      await fixture.whenStable();
      fixture.detectChanges();
    }

    function typePassword(): void {
      const input = host().querySelector<HTMLInputElement>('#password')!;
      input.value = 'Admin@123456';
      input.dispatchEvent(new Event('input'));
    }

    it('selects the only tenant using that email domain once the username is left', async () => {
      await setUpLookup();

      await typeUsernameAndLeave('alice@Corp.Example');
      expect(findTenants).toHaveBeenCalledWith('corp.example');
      await answer('corp.example', ['acme']);

      expect(TestBed.inject(TenantContextService).current()?.key).toBe('acme');
      expect(tenantRow()).toContain('acme');
      // 仍可手工切换
      expect(host().querySelector('[data-testid="tenant-switch"]')).not.toBeNull();
      expect(picker()).toBeNull();
      // 推荐只在内存里：凭据被接受前不记住
      expect(localStorage.getItem('app.tenant')).toBeNull();
    });

    it('lists several tenants without a preselection and blocks sign-in until one is chosen', async () => {
      await setUpLookup();
      await typeUsernameAndLeave('alice@group.example');
      await answer('group.example', ['acme', 'initech']);
      typePassword();

      expect(picker()).not.toBeNull();
      expect(TestBed.inject(TenantContextService).current()).toBeNull();

      await renderSubmission(fixture, () => component.onSubmit());

      expect(authService.login).not.toHaveBeenCalled();
      expect(picker()!.querySelector('hlm-field-error')!.textContent!.trim()).not.toBe('');
      expect(document.activeElement?.id).toBe('tenantChoice');

      host().querySelector<HTMLElement>('#tenantChoice')!.click();
      await fixture.whenStable();
      const option = await vi.waitFor(() => {
        const found = Array.from(document.querySelectorAll<HTMLElement>('hlm-select-item')).find(
          (item) => item.textContent!.includes('INITECH'),
        );
        expect(found).toBeDefined();
        return found!;
      });
      option.click();
      await fixture.whenStable();
      fixture.detectChanges();

      expect(TestBed.inject(TenantContextService).current()?.key).toBe('initech');
      expect(tenantRow()).toContain('initech');

      await component.onSubmit();

      expect(authService.login).toHaveBeenCalledTimes(1);
    });

    // 先单命中切到某租户，再改成多命中的域名：租户行不能还显示上一个租户
    it('shows the tenant row as pending instead of the previous suggestion when several tenants match', async () => {
      await setUpLookup();
      await typeUsernameAndLeave('alice@corp.example');
      await answer('corp.example', ['acme']);
      expect(tenantRow()).toContain('acme');

      await typeUsernameAndLeave('alice@group.example');
      await answer('group.example', ['acme', 'initech']);

      expect(picker()).not.toBeNull();
      expect(host().querySelector('[data-testid=tenant-pending]')).not.toBeNull();
      expect(tenantRow()).not.toContain('acme');
    });

    // 直接回车（或自动填充后点登录）没有失焦：提交先等同一次查询落定，再按结果的租户发请求
    it('waits for the lookup when submitting straight away and signs in under the suggested tenant', async () => {
      await setUpLookup();
      const input = username();
      input.value = 'alice@corp.example';
      input.dispatchEvent(new Event('input'));
      typePassword();
      let tenantAtLogin: string | undefined;
      authService.login.mockImplementation(() => {
        tenantAtLogin = TestBed.inject(TenantContextService).current()?.key;
        return of(undefined) as never;
      });

      const submitted = component.onSubmit();
      await vi.waitFor(() => expect(findTenants).toHaveBeenCalledWith('corp.example'));
      expect(authService.login).not.toHaveBeenCalled();

      await answer('corp.example', ['acme']);
      await submitted;

      expect(findTenants).toHaveBeenCalledTimes(1);
      expect(tenantAtLogin).toBe('acme');
    });

    // 等查询期间用户改了用户名：这次提交作废，不能把新用户名发到旧查询选出的租户
    it('abandons the submission when the username changes while the lookup is pending', async () => {
      await setUpLookup();
      const input = username();
      input.value = 'alice@corp.example';
      input.dispatchEvent(new Event('input'));
      typePassword();

      const submitted = component.onSubmit();
      await vi.waitFor(() => expect(findTenants).toHaveBeenCalledWith('corp.example'));
      input.value = 'alice@other.example';
      input.dispatchEvent(new Event('input'));
      await answer('corp.example', ['acme']);
      await submitted;

      expect(authService.login).not.toHaveBeenCalled();
      // 迟到的旧结果也不能改写租户
      expect(TestBed.inject(TenantContextService).current()).toBeNull();
    });

    it('drops the submission when the page is left while the lookup is pending', async () => {
      await setUpLookup();
      const input = username();
      input.value = 'alice@corp.example';
      input.dispatchEvent(new Event('input'));
      typePassword();

      const submitted = component.onSubmit();
      await vi.waitFor(() => expect(findTenants).toHaveBeenCalledWith('corp.example'));
      fixture.destroy();
      const subject = lookups.get('corp.example')!;
      subject.next({ tenants: [{ name: 'acme', displayName: 'ACME' }] });
      subject.complete();
      await submitted;

      expect(authService.login).not.toHaveBeenCalled();
    });

    // 查询还没回来就手填了租户：迟到的结果不能覆盖手动选择，同一域名提交也不再查
    it('keeps a tenant entered by hand while the lookup is still pending', async () => {
      await setUpLookup();
      await typeUsernameAndLeave('alice@corp.example');
      typePassword();

      component.tenantName.set('globex');
      await component.applyTenantInput();
      await answer('corp.example', ['acme']);

      expect(TestBed.inject(TenantContextService).current()?.key).toBe('globex');
      expect(picker()).toBeNull();
      await component.onSubmit();
      expect(findTenants).toHaveBeenCalledTimes(1);
      expect(authService.login).toHaveBeenCalledTimes(1);
      expect(TestBed.inject(TenantContextService).current()?.key).toBe('globex');
    });

    // 手填租户以手动为准：收起候选，租户行、下拉与请求只剩一份选定状态
    it('leaves the candidates when a tenant is entered by hand', async () => {
      await setUpLookup();
      await typeUsernameAndLeave('alice@group.example');
      await answer('group.example', ['acme', 'initech']);
      typePassword();
      expect(picker()).not.toBeNull();

      host().querySelector<HTMLElement>('[data-testid="tenant-switch"]')!.click();
      fixture.detectChanges();
      component.tenantName.set('globex');
      await component.applyTenantInput();
      fixture.detectChanges();

      expect(picker()).toBeNull();
      expect(TestBed.inject(TenantContextService).current()?.key).toBe('globex');
      await component.onSubmit();
      expect(authService.login).toHaveBeenCalledTimes(1);
      // 同一域名不再查询、也不再弹回候选
      expect(findTenants).toHaveBeenCalledTimes(1);
      expect(picker()).toBeNull();
    });

    it('keeps the current tenant when nobody uses the domain or the lookup fails', async () => {
      await setUpLookup();
      TestBed.inject(TenantContextService).set('remembered');

      await typeUsernameAndLeave('alice@nobody.example');
      await answer('nobody.example', []);
      expect(TestBed.inject(TenantContextService).current()?.key).toBe('remembered');

      await typeUsernameAndLeave('alice@broken.example');
      lookups.get('broken.example')!.error(new Error('offline'));
      await fixture.whenStable();
      expect(TestBed.inject(TenantContextService).current()?.key).toBe('remembered');

      // 不是邮箱不查
      await typeUsernameAndLeave('alice');
      expect(findTenants).toHaveBeenCalledTimes(2);
    });

    it('drops the previous candidates when the email domain changes', async () => {
      await setUpLookup();
      await typeUsernameAndLeave('alice@group.example');
      await answer('group.example', ['acme', 'initech']);
      expect(picker()).not.toBeNull();

      await typeUsernameAndLeave('alice@other.example');

      expect(picker()).toBeNull();
      expect(component.tenantCandidates()).toEqual([]);
    });

    it('does not look up the email domain when the host name has decided the tenant', async () => {
      byHost = of({ decision: 'tenant' as const, tenant: { name: 'acme' } });
      await setUpLookup();

      await typeUsernameAndLeave('alice@group.example');
      typePassword();
      await component.onSubmit();

      expect(findTenants).not.toHaveBeenCalled();
      expect(authService.login).toHaveBeenCalled();
    });
  });
  //#endif
  //#if (ExternalLogin)

  // 入口按部署实际登记的提供商渲染：固定两个按钮会让未配置的那个点进 503。
  describe('external login entries', () => {
    function entries(): string[] {
      return [
        ...(fixture.nativeElement as HTMLElement).querySelectorAll<HTMLElement>(
          '[data-testid^="external-login-"]',
        ),
      ].map((element) => element.dataset['testid']!);
    }

    it('shows no entry while the provider list is still loading', async () => {
      externalProviders = new Observable<ExternalLoginProvidersOutputDto>(() => undefined);
      await setUp();

      expect(entries()).toEqual([]);
    });

    it.each([
      [[], []],
      // 页面只内置两种入口；派生项目登记的其他提供商要自行补入口，此时不留空分隔区。
      [['custom'], []],
      [['github'], ['external-login-github']],
      [['google'], ['external-login-google']],
      [
        ['github', 'google'],
        ['external-login-github', 'external-login-google'],
      ],
    ])('renders exactly the configured providers %j', async (providers, expected) => {
      externalProviders = of({ providers });
      await setUp();

      expect(entries()).toEqual(expected);
    });

    it('keeps the divider out when no built-in entry can be rendered', async () => {
      externalProviders = of({ providers: ['custom'] });
      await setUp();

      expect(
        (fixture.nativeElement as HTMLElement).querySelector('[data-testid="external-divider"]'),
      ).toBeNull();
    });

    it('shows the normalized failure with its trace ID and clears it on retry', async () => {
      externalProviders = throwError(() =>
        ApplicationHttpError.from(
          new HttpErrorResponse({
            status: 503,
            error: { status: 503, title: 'Service Unavailable', traceId: '00-trace-01' },
          }),
        ),
      );
      await setUp();

      const trace = () =>
        (fixture.nativeElement as HTMLElement).querySelector(
          '[data-testid="external-login-failure-detail"]',
        );
      expect(trace()?.textContent?.trim()).toBe(
        'An unexpected error occurred. Please refresh the page and try again. (Trace ID: 00-trace-01)',
      );

      externalProviders = of({ providers: ['google'] });
      (fixture.nativeElement as HTMLElement)
        .querySelector<HTMLButtonElement>('[data-testid="external-login-retry"]')!
        .click();
      fixture.detectChanges();

      expect(trace()).toBeNull();
      expect(entries()).toEqual(['external-login-google']);
    });

    it('reports a failed provider list instead of treating it as unconfigured, and retries', async () => {
      externalProviders = throwError(() => new Error('unavailable'));
      await setUp();

      expect(entries()).toEqual(['external-login-retry']);

      externalProviders = of({ providers: ['github'] });
      (fixture.nativeElement as HTMLElement)
        .querySelector<HTMLButtonElement>('[data-testid="external-login-retry"]')!
        .click();
      fixture.detectChanges();

      expect(entries()).toEqual(['external-login-github']);
    });
  });
  //#endif

  describe('passkey sign-in', () => {
    let beginPasskeySignIn: Mock;
    let completePasskeySignIn: Mock;

    async function setUpPasskeys(
      config: { passkeysAvailable: boolean; allowKeepSignedIn?: boolean } = {
        passkeysAvailable: true,
      },
    ): Promise<void> {
      await setUp();
      beginPasskeySignIn = vi
        .spyOn(TestBed.inject(AccountService), 'beginPasskeySignIn')
        .mockReturnValue(of({ options: REQUEST_OPTIONS, ceremony: 'ceremony-1' })) as Mock;
      completePasskeySignIn = vi
        .spyOn(TestBed.inject(AccountService), 'completePasskeySignIn')
        .mockReturnValue(of(undefined)) as Mock;
      TestBed.inject(HttpTestingController)
        .match('/api/v1/auth/security-config')
        .forEach((request) => request.flush({ registrationEnabled: true, ...config }));
      await fixture.whenStable();
      fixture.detectChanges();
    }

    function passkeyButton(): HTMLButtonElement | null {
      return (fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>(
        '[data-testid="passkey-sign-in"]',
      );
    }

    async function clickPasskey(): Promise<void> {
      passkeyButton()!.click();
      await fixture.whenStable();
      fixture.detectChanges();
    }

    beforeEach(() => {
      // 条件式界面默认不可用：按钮用例只看到按钮发起的那一次请求
      vi.spyOn(PublicKeyCredential, 'isConditionalMediationAvailable').mockResolvedValue(false);
    });
    afterEach(() => {
      vi.useRealTimers();
      vi.restoreAllMocks();
    });

    /** 取回注册摘要之前，通行密钥入口的占位。 */
    function passkeyPlaceholder(): HTMLElement | null {
      return (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>(
        '[data-testid="passkey-sign-in-placeholder"]',
      );
    }

    // 摘要回来之前先占住通行密钥入口的位置：回来后换成按钮，下方的外部登录与注册入口不跳动
    it('reserves the passkey entry until the summary arrives, then swaps in the button', async () => {
      await setUp();
      const form = (fixture.nativeElement as HTMLElement).querySelector('form')!;

      expect(passkeyPlaceholder()).not.toBeNull();
      expect(passkeyButton()).toBeNull();
      const reserved = form.getBoundingClientRect().height;

      TestBed.inject(HttpTestingController)
        .match('/api/v1/auth/security-config')
        .forEach((request) =>
          request.flush({ registrationEnabled: true, passkeysAvailable: true }),
        );
      fixture.detectChanges();

      expect(passkeyPlaceholder()).toBeNull();
      expect(passkeyButton()).not.toBeNull();
      expect(form.getBoundingClientRect().height).toBe(reserved);
    });

    for (const [outcome, respond] of [
      ['the deployment has no passkeys', { passkeysAvailable: false }],
      ['the summary cannot be read', null],
    ] as const) {
      it(`leaves no placeholder behind when ${outcome}`, async () => {
        await setUp();

        TestBed.inject(HttpTestingController)
          .match('/api/v1/auth/security-config')
          .forEach((request) =>
            respond
              ? request.flush({ registrationEnabled: true, ...respond })
              : request.flush(null, { status: 503, statusText: 'Unavailable' }),
          );
        fixture.detectChanges();

        expect(passkeyPlaceholder()).toBeNull();
        expect(passkeyButton()).toBeNull();
      });
    }

    // 浏览器本就用不了通行密钥：入口不会出现，也就不占位
    it('reserves nothing when the browser cannot use passkeys', async () => {
      vi.stubGlobal('PublicKeyCredential', undefined);
      await setUp();

      expect(passkeyPlaceholder()).toBeNull();
      expect(passkeyButton()).toBeNull();
    });
    //#if (OpenIddictServer)

    // 通行密钥登录回到授权端点：按钮转到页面离开为止，不在离开前复位
    it('keeps the passkey button busy until it leaves for an authorization request', async () => {
      queryParams = { returnUrl: AUTHORIZE };
      vi.spyOn(navigator.credentials, 'get').mockResolvedValue(fakeAssertion());
      await setUpPasskeys();
      const leave = vi
        .spyOn(TestBed.inject(FullPageNavigationService), 'replace')
        .mockImplementation(() => undefined);

      await clickPasskey();

      expect(leave).toHaveBeenCalledExactlyOnceWith(AUTHORIZE);
      expect(authService.loadUser).not.toHaveBeenCalled();
      expect(busy(passkeyButton())).toBe(true);
    });

    it('keeps the form busy after an autofilled passkey leaves for an authorization request', async () => {
      queryParams = { returnUrl: AUTHORIZE };
      vi.mocked(PublicKeyCredential.isConditionalMediationAvailable).mockResolvedValue(true);
      let pick!: (credential: PublicKeyCredential) => void;
      vi.spyOn(navigator.credentials, 'get').mockImplementation(
        () => new Promise((resolve) => (pick = resolve)),
      );
      await setUpPasskeys();
      const leave = vi
        .spyOn(TestBed.inject(FullPageNavigationService), 'replace')
        .mockImplementation(() => undefined);
      await fixture.whenStable();

      pick(fakeAssertion('cred-auto'));
      await settle();
      await fixture.whenStable();
      fixture.detectChanges();

      expect(leave).toHaveBeenCalledExactlyOnceWith(AUTHORIZE);
      expect(busy(passkeyButton())).toBe(true);
    });
    //#endif

    it('offers the passkey button only when the deployment has passkeys', async () => {
      await setUpPasskeys({ passkeysAvailable: false });
      expect(passkeyButton()).toBeNull();

      fixture.destroy();
      TestBed.resetTestingModule();
      await setUpPasskeys();
      expect(passkeyButton()).not.toBeNull();
    });

    it('signs in with the selected passkey and finishes like any other sign-in', async () => {
      const get = vi.spyOn(navigator.credentials, 'get').mockResolvedValue(fakeAssertion('cred-1'));
      await setUpPasskeys();

      await clickPasskey();

      expect(beginPasskeySignIn).toHaveBeenCalledTimes(1);
      expect(get.mock.calls[0]![0]!.mediation).toBeUndefined();
      expect(completePasskeySignIn).toHaveBeenCalledExactlyOnceWith({
        ceremony: 'ceremony-1',
        credential: expect.objectContaining({ id: 'cred-1' }),
      });
      expect(authService.loadUser).toHaveBeenCalled();
      //#if (TenantWorkspace)
      expect(navigatedUrls()).toEqual(['/platform']);
      //#else
      expect(router.navigate).toHaveBeenCalledWith(['/workspace']);
      //#endif
    });
    //#if (IncludeMultiTenancy)

    // 仪式在取选项时绑定租户：交回断言前不接受改租户，记住的是发起时的那个
    it('keeps the tenant the passkey ceremony began under until sign-in completes', async () => {
      vi.spyOn(navigator.credentials, 'get').mockResolvedValue(fakeAssertion());
      await setUpPasskeys();
      const tenantContext = TestBed.inject(TenantContextService);
      component.tenantName.set('acme');
      await component.onConfirmTenant();
      let respond!: () => void;
      completePasskeySignIn.mockReturnValue(
        new Observable<void>((subscriber) => {
          respond = () => {
            subscriber.next();
            subscriber.complete();
          };
        }),
      );
      passkeyButton()!.click();
      await vi.waitFor(() => expect(completePasskeySignIn).toHaveBeenCalled());
      fixture.detectChanges();

      expect(
        (fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>(
          '[data-testid="tenant-switch"]',
        )!.disabled,
      ).toBe(true);
      component.tenantName.set('other');
      await component.onConfirmTenant();
      component.clearTenant();
      expect(tenantContext.current()?.key).toBe('acme');

      respond();
      await vi.waitFor(() => expect(authService.loadUser).toHaveBeenCalled());

      expect(localStorage.getItem('app.tenant')).toContain('acme');
    });
    //#endif

    it('shows a neutral note when the user cancels and keeps the form usable', async () => {
      vi.spyOn(navigator.credentials, 'get').mockRejectedValue(webAuthnError('NotAllowedError'));
      await setUpPasskeys();

      await clickPasskey();

      const host = fixture.nativeElement as HTMLElement;
      expect(host.querySelector('[data-testid="passkey-sign-in-cancelled"]')).not.toBeNull();
      expect(host.textContent).not.toContain('browser text');
      expect(completePasskeySignIn).not.toHaveBeenCalled();
      expect(passkeyButton()!.disabled).toBe(false);
    });

    it('shows a rejected passkey in place, like rejected credentials', async () => {
      vi.spyOn(navigator.credentials, 'get').mockResolvedValue(fakeAssertion());
      await setUpPasskeys();
      completePasskeySignIn.mockReturnValue(
        throwError(() =>
          ApplicationHttpError.from(
            new HttpErrorResponse({
              status: 400,
              error: {
                status: 400,
                code: 'Auth:PasskeyVerificationFailed',
                detail: "The passkey couldn't be verified.",
              },
            }),
            { method: 'POST' },
          ),
        ),
      );

      await clickPasskey();

      expect(
        (fixture.nativeElement as HTMLElement).querySelector('[data-testid="login-error"]')!
          .textContent,
      ).toContain("The passkey couldn't be verified.");
      expect(authService.loadUser).not.toHaveBeenCalled();
    });

    it('withdraws the entry when the server reports passkeys unavailable', async () => {
      await setUpPasskeys();
      beginPasskeySignIn.mockReturnValue(
        throwError(() =>
          ApplicationHttpError.from(
            new HttpErrorResponse({
              status: 400,
              error: { status: 400, code: 'Auth:PasskeyUnavailable', detail: 'Unavailable.' },
            }),
            { method: 'POST' },
          ),
        ),
      );

      await clickPasskey();

      expect(passkeyButton()).toBeNull();
    });

    it('finishes sign-in with a credential picked from autofill', async () => {
      vi.mocked(PublicKeyCredential.isConditionalMediationAvailable).mockResolvedValue(true);
      let signal: AbortSignal | undefined;
      let pick!: (credential: PublicKeyCredential) => void;
      vi.spyOn(navigator.credentials, 'get').mockImplementation((request) => {
        signal = request?.signal ?? undefined;
        return new Promise((resolve) => (pick = resolve));
      });
      await setUpPasskeys({ passkeysAvailable: true, allowKeepSignedIn: true });
      await fixture.whenStable();

      expect(navigator.credentials.get).toHaveBeenCalledWith(
        expect.objectContaining({ mediation: 'conditional' }),
      );
      expect(signal?.aborted).toBe(false);

      (fixture.nativeElement as HTMLElement)
        .querySelector<HTMLElement>('button#login-keep-signed-in')!
        .click();
      fixture.detectChanges();
      pick(fakeAssertion('cred-auto'));
      // 选中之后的提交是一串微任务（转换断言、提交、收尾），等它们落定
      await new Promise((resolve) => setTimeout(resolve));
      await fixture.whenStable();

      expect(completePasskeySignIn).toHaveBeenCalledExactlyOnceWith({
        ceremony: 'ceremony-1',
        keepSignedIn: true,
        credential: expect.objectContaining({ id: 'cred-auto' }),
      });

      // This request has completed; pending-request teardown is covered by the renewal case below.
      fixture.destroy();
    });

    it('renews autofill before the server ceremony expires and stops renewing on leaving', async () => {
      vi.mocked(PublicKeyCredential.isConditionalMediationAvailable).mockResolvedValue(true);
      const signals: AbortSignal[] = [];
      vi.spyOn(navigator.credentials, 'get').mockImplementation((request) => {
        signals.push(request!.signal!);
        return new Promise(() => undefined);
      });
      vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
      await setUpPasskeys();
      await fixture.whenStable();

      await vi.advanceTimersByTimeAsync(270_000);

      expect(signals[0].aborted).toBe(true);
      expect(beginPasskeySignIn).toHaveBeenCalledTimes(2);
      expect(signals[1].aborted).toBe(false);
      expect(completePasskeySignIn).not.toHaveBeenCalled();
      fixture.destroy();
      await vi.advanceTimersByTimeAsync(270_000);
      expect(signals[1].aborted).toBe(true);
      expect(beginPasskeySignIn).toHaveBeenCalledTimes(2);
      vi.useRealTimers();
    });

    it('aborts the autofill request before the button starts its own', async () => {
      vi.mocked(PublicKeyCredential.isConditionalMediationAvailable).mockResolvedValue(true);
      const signals: (AbortSignal | undefined)[] = [];
      vi.spyOn(navigator.credentials, 'get').mockImplementation((request) => {
        signals.push(request?.signal ?? undefined);
        return request?.mediation === 'conditional'
          ? new Promise(() => undefined)
          : Promise.resolve(fakeAssertion());
      });
      await setUpPasskeys();
      await fixture.whenStable();

      await clickPasskey();

      expect(signals[0]?.aborted).toBe(true);
      expect(completePasskeySignIn).toHaveBeenCalledTimes(1);
    });
  });
  //#if (TenantWorkspace)

  it('lands in the last available workspace after login', async () => {
    await setUp();
    fillValidCredentials();
    localStorage.setItem('last-workspace', 'acme');
    const workspace = TestBed.inject(WorkspaceContextService);
    vi.mocked(workspace.refresh).mockImplementation(async () => {
      workspace.workspaces.set([{ name: 'acme', tenantId: 'tenant-1', userId: 'member-1' }]);
    });
    await component.onSubmit();
    expect(router.navigateByUrl).toHaveBeenCalledWith('/w/acme/platform');
  });

  it('keeps an explicitly remembered host console as the landing after login', async () => {
    await setUp();
    fillValidCredentials();
    localStorage.setItem('last-workspace', '');
    const workspace = TestBed.inject(WorkspaceContextService);
    vi.mocked(workspace.refresh).mockImplementation(async () => {
      workspace.workspaces.set([{ name: 'acme', tenantId: 'tenant-1', userId: 'member-1' }]);
    });
    await component.onSubmit();
    expect(router.navigateByUrl).toHaveBeenCalledWith('/platform');
  });
  //#endif

  it('review R1 focuses invalid login fields and trims only the identifier', async () => {
    await setUp();
    await renderSubmission(fixture, () => component.onSubmit());
    const root = fixture.nativeElement as HTMLElement;
    expect(document.activeElement).toBe(root.querySelector('form input'));
    component.loginForm.usernameOrEmail().value.set('  alice  ');
    component.loginForm.password().value.set(' Password with spaces ');
    authService.login.mockReturnValue(throwError(() => new Error('Sign-in rejected')));
    await renderSubmission(fixture, () => component.onSubmit());
    expect(authService.login).toHaveBeenCalledWith({
      usernameOrEmail: 'alice',
      password: ' Password with spaces ',
    });
  });
});
