//#if (RemoteTokenAuth)
import { DOCUMENT } from '@angular/common';
//#endif
import { HttpClient, HttpContext } from '@angular/common/http';
//#if (RemoteTokenAuth)
import { DestroyRef, Injectable, Injector, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, defer, filter, fromEvent, lastValueFrom, take, tap } from 'rxjs';
//#else
import { Injectable, Injector, inject, signal } from '@angular/core';
import { Observable, defer, lastValueFrom, map, tap } from 'rxjs';
//#endif

//#if (LocalIdentity)
// prettier-ignore
import {
  PasskeyOptionsOutputDto,
  //#if (Email)
  TwoFactorEmailCodeOutputDto,
  //#endif
  TwoFactorLoginInputDto,
  TwoFactorLoginOutputDto,
} from '../../shared/dtos/account-security.dto';
import { LoginInputDto, SessionLoginOutputDto, UserOutputDto } from '../../shared/dtos/auth.dto';
//#else
import { UserOutputDto } from '../../shared/dtos/auth.dto';
//#endif
import { User } from '../../shared/models/user.model';
import { SILENT_AUTH } from '../interceptors/http-context-tokens';
//#if (RemoteTokenAuth)
import { MOCKED_URL } from '../mock/mocked-url';
//#endif
import { FullPageNavigationService } from '../routing/full-page-navigation-service';
import { AccountPreferencesService, PreferenceRead } from './account-preferences-service';
//#if (IncludeNotifications || IncludeRealTime)
import { SignalRService } from './signalr-service';
//#endif
//#if (RemoteTokenAuth)
//#if (IncludeMultiTenancy)
import { TenantContextService } from './tenant-context-service';
//#endif
//#endif

@Injectable({ providedIn: 'root' })
export class AuthService {
  //#if (LocalIdentity)
  static readonly loginUrl = '/api/v1/auth/session-login';

  //#endif
  //#if (RemoteTokenAuth)
  /** 退出端点：Mock 下以 XHR 应答，部署时整页表单 POST。 */
  static readonly logoutUrl = '/api/v1/auth/logout';

  //#endif
  private readonly http = inject(HttpClient);
  private readonly fullPage = inject(FullPageNavigationService);
  // 按需取偏好服务：它依赖语言服务，构造期注入会经 HTTP 拦截器成环
  private readonly injector = inject(Injector);
  //#if (RemoteTokenAuth)
  //#if (IncludeMultiTenancy)
  private readonly tenantContext = inject(TenantContextService);
  //#endif
  //#endif
  //#if (IncludeNotifications || IncludeRealTime)
  private readonly signalR = inject(SignalRService);
  //#endif
  //#if (RemoteTokenAuth)
  private readonly isMockedUrl = inject(MOCKED_URL);
  private readonly document = inject(DOCUMENT);
  private readonly destroyRef = inject(DestroyRef);
  private waitingForVisibleLogin = false;
  //#endif

  private readonly _currentUser = signal<User | null>(null);
  public readonly currentUser = this._currentUser.asReadonly();
  private _revision = 0;
  /** 最近一次 `loadUser()` 读到的偏好与发起时取的号，供随后建立会话时应用（见 `SessionContextService.establish`）。 */
  private _lastReadPreferences: PreferenceRead | null = null;

  /** 当前用户每写入或清空一次加一：后台读取据此判断发出之后是否已有更新的写入（见 `SessionContextService.revalidate`）。 */
  get revision(): number {
    return this._revision;
  }

  isAuthenticated(): boolean {
    return this._currentUser() !== null;
  }
  //#if (LocalIdentity)

  /** 账号密码登录；还要第二步时不下发会话，只写待完成登录的临时 Cookie 并返回可用方式。 */
  login(credentials: LoginInputDto): Observable<SessionLoginOutputDto> {
    return this.http.post<SessionLoginOutputDto>(AuthService.loginUrl, credentials);
  }
  //#endif

  // 错误按原样抛出：401（未登录）与服务故障（503/断网）由 StartupService 分别处理，
  // 吞掉异常会把认证服务故障误判成「未登录」。
  async initializeAuth(): Promise<void> {
    await lastValueFrom(this.loadUser());
  }

  loadUser(): Observable<UserOutputDto> {
    // 号在请求发出时取：之后到应用之间有写入成功或主体离开，这份 /me 就是旧的，不能覆盖写入结果
    return defer(() => {
      const ticket = this.injector.get(AccountPreferencesService).beginRead();
      return this.fetchUser().pipe(
        tap((user) => {
          this.setCurrentUser(user);
          this._lastReadPreferences = {
            ticket,
            read: {
              preferences: user.preferences ?? null,
              preferenceOverrides: user.preferenceOverrides ?? null,
            },
          };
        }),
      );
    });
  }

  /**
   * 最近一次 `loadUser()` 读到的偏好及其读取号。这里只留存不应用：应用偏好要动语言服务，而本服务在 HTTP 拦截器构造时
   * 就被注入，构造期依赖语言服务会成环。
   */
  lastReadPreferences(): PreferenceRead | null {
    return this._lastReadPreferences;
  }

  /**
   * 只取不应用：调用方确认主体没变之后再 {@link setCurrentUser}（见 `SessionContextService.revalidate`）。
   * @param silent 默认静默：启动与登录流里 /me 探测的 401 由 Guard（负责 returnUrl）与登录流各自本地处理，
   * 不触发 HTTP 拦截器的全局跳转。会话中途的重查传 `false`，401 由拦截器清会话并转去登录。
   */
  fetchUser(silent = true): Observable<UserOutputDto> {
    return this.http.get<UserOutputDto>('/api/v1/auth/me', {
      context: new HttpContext().set(SILENT_AUTH, silent),
    });
  }

  setCurrentUser(user: UserOutputDto): void {
    this._revision++;
    this._currentUser.set(new User(user));
    //#if (RemoteTokenAuth)
    //#if (IncludeMultiTenancy)
    this.tenantContext.setAuthenticatedTenant(user.tenantId ?? null);
    //#endif
    //#endif
  }

  /**
   * 清空认证数据。权限与设置的清理在 `SessionContextService.clear()`，非静默 401 与启动流都走那里。
   * 真实退出不调用它：之后整页离开，内存状态随页面重建，提前清空只会让离开前的页面先失去用户。
   */
  clearAuthData(): void {
    this._revision++;
    this._currentUser.set(null);
    this._lastReadPreferences = null;
    //#if (RemoteTokenAuth)
    //#if (IncludeMultiTenancy)
    this.tenantContext.clear();
    //#endif
    //#endif
    //#if (IncludeNotifications || IncludeRealTime)
    // 不等待：状态与连接引用在 reset() 内部同步清掉，真正的 stop() 是网络动作，
    // 让它在后台完成即可，不该把登出卡在网络上。
    void this.signalR.reset();
    //#endif
  }

  logout(): void {
    //#if (RemoteTokenAuth)
    // Mock 退出不经 OIDC 重定向链：XHR 应答后只跳一次，照旧先清空
    if (this.isMockedUrl(AuthService.logoutUrl)) {
      this.clearAuthData();
      this.http
        .post(AuthService.logoutUrl, {})
        .subscribe(() => this.fullPage.replace('/auth/login'));
      return;
    }
    //#if (IncludeNotifications || IncludeRealTime)
    // 用户留在页面上直到离开；实时连接先作废，旧主体的推送与在途异步写入不再落到界面上
    void this.signalR.reset();
    //#endif
    // 整页 POST 让官方 OIDC 退出重定向由浏览器完成，不通过 XHR 跨站跟随。
    this.fullPage.post(AuthService.logoutUrl);
    //#else
    this.endSessionAndGo('/auth/login');
    //#endif
  }
  //#if (LocalIdentity)

  /**
   * 退出后带着 `returnUrl` 回到登录页：确认身份只能靠重新登录时用（账号没有可出示的凭证，或本人用不了
   * 身份验证器）。待提交的修改与凭证都不进地址栏，回来后由本人重新发起。
   */
  signInAgain(returnUrl: string): void {
    this.endSessionAndGo(`/auth/login?returnUrl=${encodeURIComponent(returnUrl)}`);
  }

  /**
   * 二次验证：本人此刻能用的第二步方式（与登录第二步相同，含恢复码）。确认身份的对话框与 OIDC 二次验证页共用；
   * 开着第二步却一种都用不了时按登录的原因拒绝。
   */
  getStepUp(): Observable<TwoFactorLoginOutputDto> {
    return this.http.get<TwoFactorLoginOutputDto>('/api/v1/auth/step-up');
  }

  /** 二次验证：提交一种第二因子，通过后当前会话就地升为多因素，认证时刻改为此刻。 */
  completeStepUp(data: TwoFactorLoginInputDto): Observable<void> {
    return this.http.post('/api/v1/auth/step-up', data).pipe(map(() => undefined));
  }

  /** 二次验证：取用通行密钥验证的断言选项。 */
  beginStepUpPasskey(): Observable<PasskeyOptionsOutputDto> {
    return this.http.post<PasskeyOptionsOutputDto>('/api/v1/auth/step-up/passkey-options', {});
  }
  //#if (Email)

  /** 二次验证：把验证码发到本人的邮箱。 */
  sendStepUpEmailCode(): Observable<TwoFactorEmailCodeOutputDto> {
    return this.http.post<TwoFactorEmailCodeOutputDto>('/api/v1/auth/step-up/email-code', {});
  }
  //#endif

  /**
   * 没有第二因子的账号用口令确认是本人：通过后刷新会话的认证时刻（仍是单因素）。失败计入登录锁定。
   */
  verifyPassword(password: string): Observable<void> {
    return this.http
      .post('/api/v1/auth/me/reauthentication/password', { password })
      .pipe(map(() => undefined));
  }

  /**
   * 结束会话后整页离开，失败也离开：留在原页面只会对着一个已经退出（或状态不明）的会话。
   * 请求在途时用户仍显示在页面上，内存状态随新页面重建；只先作废实时连接，旧主体的推送不再落到界面上。
   */
  private endSessionAndGo(target: string): void {
    //#if (IncludeNotifications || IncludeRealTime)
    void this.signalR.reset();
    //#endif
    this.http.post('/api/v1/auth/logout', {}).subscribe({
      next: () => this.fullPage.replace(target),
      error: () => this.fullPage.replace(target),
    });
  }
  //#endif
  //#if (RemoteTokenAuth)

  startLogin(returnUrl = '/workspace'): void {
    if (this.waitingForVisibleLogin) return;

    if (this.document.visibilityState !== 'visible') {
      this.waitingForVisibleLogin = true;
      fromEvent(this.document, 'visibilitychange')
        .pipe(
          filter(() => this.document.visibilityState === 'visible'),
          take(1),
          takeUntilDestroyed(this.destroyRef),
        )
        .subscribe(() => {
          this.waitingForVisibleLogin = false;
          this.startLogin(returnUrl);
        });
      return;
    }

    if (this.isMockedUrl('/api/v1/auth/login')) {
      this.http.post('/api/v1/auth/login', {}).subscribe(() => this.fullPage.replace(returnUrl));
      return;
    }
    this.fullPage.replace(`/api/v1/auth/login?returnUrl=${encodeURIComponent(returnUrl)}`);
  }
  //#endif
}
