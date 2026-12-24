//#if (TenantWorkspace)
import { Location } from '@angular/common';
//#if (LocalIdentity)
import { HttpRequest, provideHttpClient, withInterceptors } from '@angular/common/http';
//#else
import { provideHttpClient, withInterceptors } from '@angular/common/http';
//#endif
//#else
//#if (LocalIdentity)
import { HttpRequest, provideHttpClient } from '@angular/common/http';
//#else
import { provideHttpClient } from '@angular/common/http';
//#endif
//#endif
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
//#if (LocalIdentity)
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
//#else
import { ChangeDetectionStrategy, Component } from '@angular/core';
//#endif
import { TestBed } from '@angular/core/testing';
//#if (LocalIdentity)
import { Router, withComponentInputBinding } from '@angular/router';
//#else
import { Router } from '@angular/router';
//#endif
import { RouterTestingHarness } from '@angular/router/testing';
//#if (IncludeLocalization || LocalIdentity || (TenantWorkspace && (IncludeNotifications || IncludeRealTime)))
// prettier-ignore
import {
  //#if (LocalIdentity)
  defer,
  //#endif
  //#if (TenantWorkspace && (IncludeNotifications || IncludeRealTime))
  EMPTY,
  //#endif
  //#if (LocalIdentity)
  Observable,
  //#endif
  //#if (IncludeLocalization || LocalIdentity)
  of,
  //#endif
  //#if (LocalIdentity)
  throwError,
  //#endif
} from 'rxjs';
//#endif

//#if (LocalIdentity)
import {
  confirmWithCode,
  reauthenticateCancelButton,
  reauthenticateClosed,
  reauthenticateForm,
  reauthenticationAuthStub,
  reauthenticationRequired,
} from '../../../../core/components/reauthenticate-dialog/reauthenticate-dialog.testing';
//#endif
//#if (TenantWorkspace)
import { authGuard } from '../../../../core/guards/auth-guard';
import { workspaceGuard } from '../../../../core/guards/workspace-guard';
//#endif
//#if (IncludeLocalization)
import { provideTranslocoTesting } from '../../../../core/i18n/transloco.testing';
//#endif
//#if (TenantWorkspace && IncludeLocalization)
import { acceptLanguageInterceptor } from '../../../../core/interceptors/accept-language-interceptor';
//#endif
//#if (TenantWorkspace)
import { workspaceInterceptor } from '../../../../core/interceptors/workspace-interceptor';
//#endif
import { provideAppRouter } from '../../../../core/routing/router-config';
import { AuthService } from '../../../../core/services/auth-service';
//#if (TenantWorkspace && IncludeLocalization)
import { LanguageService } from '../../../../core/services/language-service';
//#endif
//#if (TenantWorkspace && (IncludeNotifications || IncludeRealTime))
import { SignalRService } from '../../../../core/services/signalr-service';
//#endif
//#if (TenantWorkspace)
import { StartupService } from '../../../../core/services/startup-service';
//#endif
//#if (LocalIdentity)
import { SettingService } from '../../../../core/settings/setting-service';
//#endif
import { SettingOutputDto } from '../../../../core/settings/setting.dto';
//#if (LocalIdentity)
import { SETTING_WRITE_GUARD, SettingWriteGuard } from '../../settings-page-state';
//#endif
//#if (TenantWorkspace)
import { PersonalSettings } from '../personal-settings/personal-settings';
//#endif
//#if (TenantWorkspace || LocalIdentity)
import { SettingSection } from '../setting-section/setting-section';
//#endif
import { SystemSettings } from './system-settings';

function row(name: string, group: string, canManage = true, hostScope = false): SettingOutputDto {
  return {
    name,
    displayName: name,
    group,
    groupDisplayName: group,
    userValue: null,
    tenantValue: null,
    defaultValue: null,
    allowsTenantScope: !hostScope,
    allowsUserScope: false,
    allowsHostScope: hostScope,
    minimum: null,
    maximum: null,
    canManage,
  };
}

@Component({
  selector: 'app-test-settings-panel',
  template: '',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class Panel {}

/** 面板来自可管理的分组：说明按分组标识取，后端新增而前端没登记的分组照常出现、只是没有说明。 */
describe('SystemSettings panels', () => {
  const description = 'Log detail, request logging and telemetry export';
  let harness: RouterTestingHarness;

  async function render(
    settings: SettingOutputDto[] = [
      row('Logging.MinimumLevel', 'Operations'),
      row('Custom.Probe', 'CustomGroup'),
    ],
    url = '/settings',
  ): Promise<HTMLElement> {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideAppRouter([
          {
            path: 'settings',
            component: SystemSettings,
            children: [{ path: ':group', component: Panel }],
          },
        ]),
        {
          provide: AuthService,
          useValue: { clearAuthData: () => undefined, currentUser: () => null },
        },
        //#if (IncludeLocalization)
        // 设置页的词条在 settings 作用域里；只给本用例要断言的那一条
        ...provideTranslocoTesting(['en'], {
          getTranslation: (lang: string) =>
            of(
              lang === 'settings/en'
                ? {
                    groupDescriptions: { Operations: description },
                    hostScope: { hint: 'One value for the whole system' },
                  }
                : {},
            ),
        }),
        //#endif
      ],
    });
    harness = await RouterTestingHarness.create(url);
    TestBed.inject(HttpTestingController).expectOne('/api/v1/settings').flush(settings);
    await harness.fixture.whenStable();
    return harness.fixture.nativeElement as HTMLElement;
  }

  const panelDescription = (host: HTMLElement) =>
    host.querySelector('h3')?.closest('header')?.querySelector('p')?.textContent?.trim() ?? null;

  afterEach(() => TestBed.inject(HttpTestingController).verify());

  it('describes a known group and leaves an unknown group without a description', async () => {
    const host = await render();

    // 没带面板时落到第一个面板
    await vi.waitFor(() =>
      expect(host.querySelector('h3')?.textContent?.trim()).toBe('Operations'),
    );
    expect(panelDescription(host)).toBe(description);

    await harness.navigateByUrl('/settings/custom-group');
    expect(host.querySelector('h3')?.textContent?.trim()).toBe('CustomGroup');
    expect(panelDescription(host)).toBeNull();
  });

  //#if (!IncludeLocalization)
  // 不含本地化时后端不翻译分组名：已登记的分组给英文标题，不露出 PascalCase 键名
  it('shows an English title for a known group without localization', async () => {
    const host = await render([row('Audit.RetentionDays', 'Retention')]);

    await vi.waitFor(() =>
      expect(host.querySelector('h3')?.textContent?.trim()).toBe('Data retention'),
    );
  });

  //#endif
  // 只有系统设置入口、没有任何分组的管理子权限：面板导航为空，给出说明而不是一片空白
  it('explains that nothing can be managed when no group is manageable', async () => {
    const host = await render([row('Security.RequireTwoFactor', 'Security', false)]);

    await vi.waitFor(() =>
      expect(host.querySelector('[data-testid="settings-empty"]')).not.toBeNull(),
    );
    expect(host.querySelector('h3')).toBeNull();
  });

  // 收藏的面板地址：回到不带面板的地址，只留本页这一份空态，不再激活面板
  it('leaves a bookmarked panel when no group is manageable', async () => {
    const host = await render(
      [row('Security.RequireTwoFactor', 'Security', false)],
      '/settings/operations',
    );

    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/settings'));
    expect(host.querySelectorAll('[data-testid="settings-empty"]')).toHaveLength(1);
  });

  it('leaves out groups the user cannot manage', async () => {
    const host = await render([
      row('Security.RequireTwoFactor', 'Security', false),
      row('Logging.MinimumLevel', 'Operations'),
    ]);

    await vi.waitFor(() =>
      expect(host.querySelector('h3')?.textContent?.trim()).toBe('Operations'),
    );
    expect(host.textContent).not.toContain('Security');
    expect(host.querySelector('[data-testid="settings-empty"]')).toBeNull();
  });

  // 整组都是进程级设置：标题旁给信息图标，提示影响范围与多久在所有服务器生效；其余面板没有
  it('puts a hint beside the title of a panel whose settings are all process-wide', async () => {
    const host = await render([
      row('Logging.MinimumLevel', 'Operations', true, true),
      row('Security.Probe', 'Security'),
    ]);

    await vi.waitFor(() =>
      expect(host.querySelector('h3')?.textContent?.trim()).toBe('Operations'),
    );
    expect(host.querySelector('[data-testid="settings-panel-hint"]')).not.toBeNull();

    await harness.navigateByUrl('/settings/security');
    expect(host.querySelector('[data-testid="settings-panel-hint"]')).toBeNull();
  });
});
//#if (LocalIdentity)

@Component({
  selector: 'app-test-guarded-panel',
  template: '',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class GuardedPanel {
  static guard: SettingWriteGuard | null = null;

  constructor() {
    GuardedPanel.guard = inject(SETTING_WRITE_GUARD);
  }
}

/**
 * 系统设置的写入经确认身份：要求近期验证时弹出「确认是你本人」，验证后重发；本人取消时写入不发值就完成，
 * 面板据此把控件拨回原值。
 */
describe('SystemSettings write guard', () => {
  let auth: ReturnType<typeof reauthenticationAuthStub>;
  let harness: RouterTestingHarness;

  beforeEach(async () => {
    auth = reauthenticationAuthStub();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideAppRouter([
          {
            path: 'settings',
            component: SystemSettings,
            children: [{ path: ':group', component: GuardedPanel }],
          },
        ]),
        {
          provide: AuthService,
          useValue: { ...auth, clearAuthData: () => undefined, currentUser: () => null },
        },
        //#if (IncludeLocalization)
        ...provideTranslocoTesting(['en']),
        //#endif
      ],
    });
    harness = await RouterTestingHarness.create('/settings/security');
    TestBed.inject(HttpTestingController)
      .expectOne('/api/v1/settings')
      .flush([row('Security.RecentVerification.Enabled', 'Security')]);
    await harness.fixture.whenStable();
  });

  afterEach(async () => {
    await reauthenticateClosed(harness.fixture);
    TestBed.inject(HttpTestingController).verify();
  });

  function guardedWrite(): { send: () => Observable<void>; calls: () => number } {
    let calls = 0;
    return {
      send: () =>
        defer(() => (++calls === 1 ? throwError(() => reauthenticationRequired()) : of(undefined))),
      calls: () => calls,
    };
  }

  it('verifies and sends the write again', async () => {
    const write = guardedWrite();
    const sent = vi.fn();

    GuardedPanel.guard!(write.send).subscribe(sent);
    await vi.waitFor(() => expect(reauthenticateForm()).not.toBeNull());
    await confirmWithCode(harness.fixture, '123456');

    expect(auth.completeStepUp).toHaveBeenCalledExactlyOnceWith({ code: '123456' });
    expect(write.calls()).toBe(2);
    expect(sent).toHaveBeenCalledOnce();
  });

  it('completes without sending when cancelled', async () => {
    const write = guardedWrite();
    const sent = vi.fn();
    const complete = vi.fn();

    GuardedPanel.guard!(write.send).subscribe({ next: sent, complete });
    await vi.waitFor(() => expect(reauthenticateForm()).not.toBeNull());
    reauthenticateCancelButton()!.click();
    await harness.fixture.whenStable();

    expect(complete).toHaveBeenCalledOnce();
    expect(sent).not.toHaveBeenCalled();
    expect(write.calls()).toBe(1);
  });
});

/**
 * 真实面板的写入链：面板用 `firstValueFrom` 取写入结果，收到重发成功的第一个值就退订。
 * 对话框必须在交出这个值之前收起，否则停在「验证中」，取消与 Esc 都不可用。
 */
describe('SystemSettings write guard on a settings panel', () => {
  const name = 'Probe.Switch';
  let auth: ReturnType<typeof reauthenticationAuthStub>;
  let harness: RouterTestingHarness;
  let http: HttpTestingController;

  const probe = (tenantValue: string | null): SettingOutputDto => ({
    ...row(name, 'Security'),
    isBoolean: true,
    defaultValue: 'false',
    tenantValue,
  });

  beforeEach(async () => {
    auth = reauthenticationAuthStub();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideAppRouter(
          [
            {
              path: 'settings',
              component: SystemSettings,
              children: [{ path: ':group', component: SettingSection, data: { scope: 'system' } }],
            },
          ],
          withComponentInputBinding(),
        ),
        {
          provide: AuthService,
          useValue: { ...auth, clearAuthData: () => undefined, currentUser: () => null },
        },
        //#if (IncludeLocalization)
        ...provideTranslocoTesting(['en']),
        //#endif
      ],
    });
    harness = await RouterTestingHarness.create('/settings/security');
    http = TestBed.inject(HttpTestingController);
    http.expectOne('/api/v1/settings').flush([probe(null)]);
    await harness.fixture.whenStable();
  });

  afterEach(async () => {
    await reauthenticateClosed(harness.fixture);
    http.verify();
  });

  it('closes the dialog after the replayed write and lets the next write through', async () => {
    // 第一次写入要求近期验证；重发与之后的写入走真实请求，响应异步到达（同步完成的桩测不出提前退订）
    const save = vi
      .spyOn(TestBed.inject(SettingService), 'saveSetting')
      .mockImplementationOnce(() => throwError(() => reauthenticationRequired()));
    const host = harness.fixture.nativeElement as HTMLElement;
    const control = () =>
      host.querySelector<HTMLElement>(`[data-testid="setting-switch-${name}"] [role="switch"]`)!;
    const write = (request: HttpRequest<unknown>) =>
      request.method === 'PUT' && request.url.startsWith('/api/v1/settings/');

    control().click();
    await vi.waitFor(() => expect(reauthenticateForm()).not.toBeNull());
    await confirmWithCode(harness.fixture, '123456');
    await vi.waitFor(() => http.expectOne(write).flush(null));
    await vi.waitFor(() => http.expectOne('/api/v1/settings').flush([probe('true')]));

    expect(await reauthenticateClosed(harness.fixture)).toBe(true);

    harness.fixture.detectChanges();
    control().click();
    await vi.waitFor(() => http.expectOne(write).flush(null));
    await vi.waitFor(() => http.expectOne('/api/v1/settings').flush([probe('false')]));
    await harness.fixture.whenStable();

    expect(save).toHaveBeenCalledTimes(3);
    expect(auth.completeStepUp).toHaveBeenCalledOnce();
    expect(reauthenticateForm()).toBeNull();
  });

  // 外壳提供的包装把取消当作没写：开关拨回原值、不显示失败、不重发
  it('treats a cancelled verification as no write and restores the switch', async () => {
    const save = vi
      .spyOn(TestBed.inject(SettingService), 'saveSetting')
      .mockImplementationOnce(() => throwError(() => reauthenticationRequired()));
    const host = harness.fixture.nativeElement as HTMLElement;
    const control = () =>
      host.querySelector<HTMLElement>(`[data-testid="setting-switch-${name}"] [role="switch"]`)!;

    control().click();
    // 等确认框或行上的结果，取消后等这一行退出「保存中」（含最短显示时长）再看结果
    await expect
      .poll(() => reauthenticateForm() ?? host.querySelector('hlm-field-error'))
      .not.toBeNull();
    reauthenticateCancelButton()?.click();
    await expect.poll(() => host.querySelector('hlm-spinner')).toBeNull();
    await harness.fixture.whenStable();

    expect(host.querySelector('hlm-field-error')).toBeNull();
    expect(save).toHaveBeenCalledOnce();
    expect(control().getAttribute('aria-checked')).toBe('false');
  });
});
//#endif
//#if (TenantWorkspace)

describe('SystemSettings startup reads', () => {
  const path = '/w/acme/platform/settings';
  const settingsPath = '/api/v1/settings';
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideAppRouter([
          {
            path: 'w/:workspace/platform/settings',
            component: SystemSettings,
            canActivate: [authGuard, workspaceGuard],
          },
          {
            path: 'w/:workspace/workspace/settings',
            component: PersonalSettings,
            canActivate: [authGuard, workspaceGuard],
            children: [{ path: 'preferences', component: SettingSection }],
          },
          {
            path: 'w/:workspace/platform',
            component: Panel,
            canActivate: [authGuard, workspaceGuard],
          },
        ]),
        // prettier-ignore
        provideHttpClient(withInterceptors([
          //#if (IncludeLocalization)
          acceptLanguageInterceptor,
          //#endif
          workspaceInterceptor,
        ])),
        provideHttpClientTesting(),
        //#if (IncludeLocalization)
        ...provideTranslocoTesting(['en', 'zh-CN']),
        //#endif
        //#if (IncludeNotifications || IncludeRealTime)
        {
          provide: SignalRService,
          useValue: { sessionRejected$: EMPTY, reset: vi.fn(), setWorkspace: vi.fn() },
        },
        //#endif
      ],
    });
    //#if (IncludeLocalization)
    localStorage.setItem(LanguageService.STORAGE_KEY, 'en');
    //#endif
    TestBed.inject(Location).replaceState(path);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  async function start(failed: boolean, language?: string) {
    const done = TestBed.inject(StartupService).load();
    const preferences = language ? { language, timeZone: null, theme: null } : null;
    http.expectOne('/api/v1/auth/me').flush({
      id: 'signed-in',
      username: 'admin',
      preferences,
      preferenceOverrides: preferences,
    });
    const directory = await vi.waitFor(() => http.expectOne('/api/v1/auth/me/workspaces'));
    directory.flush([{ name: 'acme', tenantId: 't1', userId: 'acme-member' }]);
    http
      .match('/api/v1/permissions/current')
      .forEach((pending) =>
        pending.flush({ permissions: ['App.Settings'], isSuperAdmin: false, versionToken: 'v1' }),
      );
    const firstRead = http.expectOne(settingsPath);
    expect(firstRead.request.headers.get('X-Workspace')).toBe('acme');
    //#if (IncludeLocalization)
    expect(firstRead.request.headers.get('Accept-Language')).toBe('en');
    //#endif
    if (failed) {
      firstRead.flush(null, { status: 503, statusText: 'Unavailable' });
    } else {
      firstRead.flush([]);
    }
    await done;

    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(path, SystemSettings);
    return harness;
  }

  it('reads system settings only once on a cold deep link', async () => {
    const harness = await start(false);
    http.expectNone(settingsPath);
    await harness.fixture.whenStable();

    await harness.navigateByUrl('/w/acme/platform', Panel);
    http.expectNone((request) => request.url.startsWith('/api/v1/'));
    await harness.navigateByUrl(path, SystemSettings);
    http.expectNone((request) => request.url.startsWith('/api/v1/'));
  });

  it('reads system settings again after failed startup', async () => {
    const harness = await start(true);
    const read = http.expectOne(settingsPath);
    expect(read.request.headers.get('X-Workspace')).toBe('acme');
    read.flush([]);
    await harness.fixture.whenStable();
  });
  it('reads account settings without the workspace header', async () => {
    const harness = await start(false);
    http.expectNone(settingsPath);

    await harness.navigateByUrl('/w/acme/workspace/settings/preferences', PersonalSettings);
    const read = http.expectOne(settingsPath);
    expect(read.request.headers.has('X-Workspace')).toBe(false);
    read.flush([]);
    await harness.fixture.whenStable();
  });
  //#if (IncludeLocalization)

  it('reads settings again when startup used a different request language', async () => {
    const harness = await start(false, 'zh-CN');
    const read = http.expectOne(settingsPath);
    expect(read.request.headers.get('Accept-Language')).toBe('zh-CN');
    read.flush([]);
    await harness.fixture.whenStable();
  });

  it('reads settings once in the new language when it changes on the page', async () => {
    const harness = await start(false);
    http.expectNone(settingsPath);
    await TestBed.inject(LanguageService).applyAccountLang('zh-CN');

    const read = http.expectOne(settingsPath);
    expect(read.request.headers.get('Accept-Language')).toBe('zh-CN');
    read.flush([]);
    await harness.fixture.whenStable();
  });
  //#endif
});
//#endif
