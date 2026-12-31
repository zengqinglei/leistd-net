import { HttpClient, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { inject, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
//#if (IncludeLocalization)
import { TranslocoService } from '@jsverse/transloco';
//#endif
// prettier-ignore
import { firstValueFrom,
  //#if (IncludeLocalization)
  of,
  //#endif
} from 'rxjs';
import { page, userEvent } from 'vitest/browser';

//#if (IncludeLocalization)
import { provideTranslocoTesting } from '../../../../../../core/i18n/transloco.testing';
//#endif
//#if (Email)
import { AuthService } from '../../../../../../core/services/auth-service';
//#endif
import {
  DesktopPermission,
  NotificationAlertService,
} from '../../../../../../core/services/notification-alert-service';
import { SessionContextService } from '../../../../../../core/services/session-context-service';
import { SettingOutputDto } from '../../../../../../core/settings/setting.dto';
import { ACCOUNT_PREFERENCE_SOURCE } from '../../../../setting-choices';
import { SettingsPageState } from '../../../../settings-page-state';
import { SettingSection } from '../../setting-section';
import { partitionNotificationSettings } from './notification-settings';
//#if (IncludeLocalization)

const WORDS = {
  settings: {
    notifications: {
      types: { System: { title: 'System notifications', description: 'Messages' } },
      channels: { InApp: 'In-app', Email: 'Email' },
      separator: ', ',
      none: 'Not received',
      //#if (Email)
      verifyEmail: 'Verify email',
      //#endif
      mandatory: 'Always delivered: {{channels}}',
      allowBrowser: 'Allow this browser',
      blocked: 'Blocked. Allow it in the site settings',
    },
  },
};
//#endif

function setting(
  name: string,
  value: boolean,
  overrides: Partial<SettingOutputDto> = {},
): SettingOutputDto {
  return {
    name,
    displayName: name,
    group: 'Notifications',
    groupDisplayName: 'Notifications',
    userValue: null,
    tenantValue: null,
    defaultValue: String(value),
    allowsTenantScope: false,
    allowsUserScope: true,
    allowsHostScope: false,
    isBoolean: true,
    canManage: false,
    ...overrides,
  };
}

/** `Probe` 类型与 `Chat` 渠道没有词条：分区只看设置名。 */
const SNAPSHOT = [
  setting('Notifications.Channels.Email', true),
  setting('Notifications.Channels.Chat', false),
  setting('Notifications.System.InApp', true),
  setting('Notifications.System.Email', false),
  setting('Notifications.System.Chat', false),
  setting('Notifications.Probe.InApp', true, { isReadOnly: true }),
  setting('Notifications.Probe.Email', true),
  setting('Notifications.Probe.Chat', false),
  setting('Notifications.Alerts.Sound', true),
  setting('Notifications.Alerts.Desktop', false),
];

describe('partitionNotificationSettings', () => {
  it('reads types, channels and alert methods from the setting names', () => {
    const partition = partitionNotificationSettings([
      ...SNAPSHOT,
      setting('Notifications.Retention', true),
    ]);

    expect(partition.channels.map((item) => item.channel)).toEqual(['Email', 'Chat']);
    expect(partition.types.map((item) => item.type)).toEqual(['System', 'Probe']);
    expect(partition.types[0].choices.map((item) => item.channel)).toEqual([
      'InApp',
      'Email',
      'Chat',
    ]);
    expect(partition.alerts).toHaveLength(2);
    expect(partition.others.map((item) => item.name)).toEqual(['Notifications.Retention']);
  });
});

describe('Notification settings panel', () => {
  let fixture: ComponentFixture<SettingSection>;
  let http: HttpTestingController;
  const permission = signal<DesktopPermission>('default');
  const requestPermission = vi.fn<() => Promise<void>>();
  //#if (Email)
  const currentUser = signal({ isEmailVerified: true });
  //#endif

  async function render(settings: SettingOutputDto[] = SNAPSHOT): Promise<HTMLElement> {
    TestBed.configureTestingModule({
      imports: [SettingSection],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        SettingsPageState,
        {
          provide: SessionContextService,
          useFactory: () => {
            const client = inject(HttpClient);
            return {
              refreshSettings: () =>
                firstValueFrom(client.get<SettingOutputDto[]>('/api/v1/settings')),
            };
          },
        },
        {
          provide: ACCOUNT_PREFERENCE_SOURCE,
          useValue: { preferences: signal(null), overrides: signal(null), known: signal(true) },
        },
        //#if (Email)
        { provide: AuthService, useValue: { currentUser: currentUser.asReadonly() } },
        //#endif
        {
          provide: NotificationAlertService,
          useValue: { permission: permission.asReadonly(), requestPermission },
        },
        //#if (IncludeLocalization)
        ...provideTranslocoTesting(['en'], { getTranslation: () => of(WORDS) }),
        //#endif
      ],
    });
    //#if (IncludeLocalization)
    await firstValueFrom(TestBed.inject(TranslocoService).load('en'));
    //#endif
    fixture = TestBed.createComponent(SettingSection);
    fixture.componentRef.setInput('group', 'notifications');
    http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    http.expectOne('/api/v1/settings').flush(settings);
    await settle();
    return fixture.nativeElement as HTMLElement;
  }

  async function settle(): Promise<void> {
    await fixture.whenStable();
    fixture.detectChanges();
  }

  beforeEach(() => {
    permission.set('default');
    requestPermission.mockReset().mockResolvedValue();
    //#if (Email)
    currentUser.set({ isEmailVerified: true });
    //#endif
  });

  afterEach(() => {
    fixture.destroy();
  });

  const sections = (host: HTMLElement) =>
    [...host.querySelectorAll('[data-testid="notification-section"]')].map((section) =>
      section.getAttribute('data-section'),
    );
  const trigger = (host: HTMLElement, type: string) =>
    host.querySelector<HTMLButtonElement>(`#notification-type-${type}`)!;
  /** 触发框上看得见的字：有选中时占位仍在 DOM 里，只是不显示。 */
  const shown = (host: HTMLElement, type: string) => trigger(host, type).innerText.trim();
  const options = () => [...document.querySelectorAll<HTMLElement>('hlm-select-item')];
  const option = (label: string) =>
    options().find((item) => item.textContent.trim().startsWith(label))!;

  /** 应答一次写入与随后的快照刷新。 */
  async function answerWrite(snapshot: SettingOutputDto[]): Promise<unknown> {
    const request = await vi.waitFor(() => http.expectOne('/api/v1/settings/current-user'));
    request.flush(null);
    const refresh = await vi.waitFor(() => http.expectOne('/api/v1/settings'));
    refresh.flush(snapshot);
    await settle();
    return request.request.body;
  }

  it('shows the three sections with one row per type', async () => {
    const host = await render();

    expect(sections(host)).toEqual(['channels', 'types', 'alerts']);
    expect(host.querySelector('[data-setting-name="Notifications.Channels.Email"]')).not.toBeNull();
    expect(shown(host, 'System')).toBe('In-app');
    expect(shown(host, 'Probe')).toBe('In-app, Email');
    expect(host.querySelector('[data-notification-type="Probe"] label')?.textContent?.trim()).toBe(
      'Probe',
    );
    // 锁定的渠道写明原因
    expect(
      host.querySelector('[data-notification-type="Probe"] hlm-field-description')?.textContent,
    ).toContain('Always delivered: In-app');
    expect(host.querySelector('[data-setting-name="Notifications.System.InApp"]')).toBeNull();
  });

  it('puts the channel list under the name across the whole row on a phone', async () => {
    onTestFinished(() => page.viewport(1280, 800));
    const host = await render();
    const rect = (selector: string) =>
      host.querySelector(`[data-notification-type="System"]${selector}`)!.getBoundingClientRect();
    const box = () => trigger(host, 'System').getBoundingClientRect();

    await page.viewport(1024, 800);
    expect(box().top).toBeLessThan(rect(' label').bottom);

    await page.viewport(390, 844);
    expect(box().top).toBeGreaterThanOrEqual(rect(' label').bottom);
    expect(box().width).toBeCloseTo(rect('').width, 0);
    expect(document.documentElement.scrollWidth).toBeLessThanOrEqual(390);
  });

  it('leaves out the channel section without external channels', async () => {
    const host = await render([setting('Notifications.System.InApp', false)]);

    expect(sections(host)).toEqual(['types']);
    expect(shown(host, 'System')).toBe('Not received');
  });

  it('writes only the chosen combination and keeps locked channels checked', async () => {
    const host = await render();
    await userEvent.click(page.elementLocator(trigger(host, 'Probe')));
    // Chat 渠道关着，不列出
    await vi.waitFor(() => expect(options()).toHaveLength(2));

    expect(option('In-app').getAttribute('aria-selected')).toBe('true');
    expect(option('In-app').getAttribute('aria-disabled')).toBe('true');

    await userEvent.click(page.elementLocator(option('Email')));

    expect(await answerWrite(SNAPSHOT)).toEqual({
      name: 'Notifications.Probe.Email',
      value: 'false',
    });
  });

  it('keeps the keyboard position when a save completes with the list open', async () => {
    const chosen = SNAPSHOT.map((item) =>
      item.name === 'Notifications.System.Email' ? { ...item, userValue: 'true' } : item,
    );
    const host = await render();
    trigger(host, 'System').focus();
    await userEvent.keyboard('{Enter}');
    await vi.waitFor(() => expect(options()).toHaveLength(2));

    // 当前项由下拉自己标记
    const atInApp = () => option('In-app').hasAttribute('data-highlighted');

    // 勾选邮件并渲染出来后移回站内，写入在此之后才完成
    await userEvent.keyboard('{ArrowDown}{Enter}');
    await vi.waitFor(() => expect(option('Email').getAttribute('aria-selected')).toBe('true'));
    await userEvent.keyboard('{ArrowUp}');
    await vi.waitFor(() => expect(atInApp()).toBe(true));
    await answerWrite(chosen);
    expect(atInApp()).toBe(true);
    await userEvent.keyboard('{Enter}');

    expect(await answerWrite(chosen)).toEqual({
      name: 'Notifications.System.InApp',
      value: 'false',
    });
  });

  it('hides a closed channel and brings the saved choice back when it reopens', async () => {
    const chosen = SNAPSHOT.map((item) =>
      item.name === 'Notifications.System.Chat' ? { ...item, userValue: 'true' } : item,
    );
    const host = await render(chosen);
    expect(shown(host, 'System')).toBe('In-app');

    host
      .querySelector<HTMLButtonElement>(
        '[data-setting-name="Notifications.Channels.Chat"] [role="switch"]',
      )!
      .click();

    expect(
      await answerWrite(
        chosen.map((item) =>
          item.name === 'Notifications.Channels.Chat' ? { ...item, userValue: 'true' } : item,
        ),
      ),
    ).toEqual({ name: 'Notifications.Channels.Chat', value: 'true' });
    expect(shown(host, 'System')).toBe('In-app, Chat');
  });
  //#if (Email)

  it('disables a channel that cannot be used yet and links to where to fix it', async () => {
    currentUser.set({ isEmailVerified: false });
    const host = await render();
    const row = () =>
      host.querySelector<HTMLElement>('[data-setting-name="Notifications.Channels.Email"]')!;
    const toggle = () => row().querySelector<HTMLButtonElement>('[role="switch"]')!;
    const link = () =>
      row().querySelector<HTMLAnchorElement>(
        '[data-testid="setting-action-Notifications.Channels.Email"]',
      );

    expect(toggle().disabled).toBe(true);
    expect(toggle().getAttribute('aria-checked')).toBe('false');
    expect(link()?.textContent?.trim()).toBe('Verify email');
    expect(link()?.getAttribute('href')).toBe('/workspace/settings/profile');
    expect(shown(host, 'Probe')).toBe('In-app');

    currentUser.set({ isEmailVerified: true });
    await settle();

    expect(toggle().disabled).toBe(false);
    expect(link()).toBeNull();
    expect(shown(host, 'Probe')).toBe('In-app, Email');
  });
  //#endif

  it('restores the combinations overridden in a row', async () => {
    const host = await render(
      SNAPSHOT.map((item) =>
        item.name === 'Notifications.System.Email' ? { ...item, userValue: 'true' } : item,
      ),
    );
    expect(shown(host, 'System')).toBe('In-app, Email');

    host.querySelector<HTMLButtonElement>('[data-testid="notification-restore-System"]')!.click();

    expect(await answerWrite(SNAPSHOT)).toEqual({
      name: 'Notifications.System.Email',
      value: null,
    });
    expect(shown(host, 'System')).toBe('In-app');
  });

  it('asks for browser permission when desktop notifications are turned on', async () => {
    const host = await render();
    const toggle = () =>
      host.querySelector<HTMLButtonElement>(
        '[data-setting-name="Notifications.Alerts.Desktop"] [role="switch"]',
      )!;
    const allow = () =>
      host.querySelector('[data-testid="setting-action-Notifications.Alerts.Desktop"]');
    expect(allow()).toBeNull();

    toggle().click();
    await answerWrite(
      SNAPSHOT.map((item) =>
        item.name === 'Notifications.Alerts.Desktop' ? { ...item, userValue: 'true' } : item,
      ),
    );

    expect(requestPermission).toHaveBeenCalledTimes(1);
    // 账号已开而本浏览器还没授权：给申请入口
    expect(allow()?.textContent?.trim()).toMatch(/allow/i);

    permission.set('granted');
    fixture.detectChanges();
    expect(allow()).toBeNull();
  });

  it('says how to recover when the browser blocks desktop notifications', async () => {
    permission.set('denied');
    const host = await render(
      SNAPSHOT.map((item) =>
        item.name === 'Notifications.Alerts.Desktop' ? { ...item, userValue: 'true' } : item,
      ),
    );
    const row = () =>
      host.querySelector('[data-setting-name="Notifications.Alerts.Desktop"]')!.textContent;

    expect(row()).toContain('site settings');

    permission.set('granted');
    fixture.detectChanges();
    expect(row()).not.toContain('site settings');
  });

  it('hides desktop notifications where the browser cannot show them', async () => {
    permission.set('unsupported');
    const host = await render();

    expect(host.querySelector('[data-setting-name="Notifications.Alerts.Sound"]')).not.toBeNull();
    expect(host.querySelector('[data-setting-name="Notifications.Alerts.Desktop"]')).toBeNull();
  });
});
