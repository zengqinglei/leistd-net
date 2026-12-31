//#if (LocalIdentity)
import { Component, provideZonelessChangeDetection, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { throwError, Observable, of } from 'rxjs';
import { userEvent } from 'vitest/browser';

//#if (IncludeLocalization)
import { provideTranslocoTesting } from '../../../../../../core/i18n/transloco.testing';
//#endif
import {
  renderSubmission,
  rejectedField,
} from '../../../../../../core/validation/form-submission.testing';
import {
  CreateOpenApplicationInputDto,
  OpenApplicationOutputDto,
  OpenApplicationScopeOutputDto,
  UpdateOpenApplicationInputDto,
} from '../../../../dtos/open-application.dto';
import { OpenApplicationEditDialog } from './open-application-edit-dialog';

/** 新建先选类型，协议设置由类型决定；编辑沿用登记的类型与特殊授权。 */
@Component({
  imports: [OpenApplicationEditDialog],
  template: `
    <app-open-application-edit-dialog
      [(visible)]="visible"
      [application]="application()"
      [saveAction]="saveAction"
      [editing]="editing()"
      [loadError]="loadError()"
      [scopesLoading]="scopesLoading()"
      [scopesError]="scopesError()"
      [scopes]="scopes()"
    />
  `,
})
class HostComponent {
  readonly visible = signal(true);
  readonly editing = signal(false);
  readonly loadError = signal<string | null>(null);
  readonly scopesLoading = signal(false);
  readonly scopesError = signal<string | null>(null);
  readonly scopes = signal<OpenApplicationScopeOutputDto[]>([
    { name: 'openid', displayName: 'OpenID' },
    { name: 'identity-api', displayName: 'Identity API' },
  ]);
  readonly application = signal<OpenApplicationOutputDto | null>(null);
  readonly saved: (CreateOpenApplicationInputDto | UpdateOpenApplicationInputDto)[] = [];
  request: Observable<unknown> = of(undefined);
  readonly saveAction = (dto: CreateOpenApplicationInputDto | UpdateOpenApplicationInputDto) => {
    this.saved.push(dto);
    return this.request;
  };
}

function registered(sessionBound?: boolean): OpenApplicationOutputDto {
  return {
    id: 'bff',
    clientId: 'bff',
    applicationType: 'web',
    clientType: 'confidential',
    redirectUris: ['https://bff.example.test/signin-oidc'],
    postLogoutRedirectUris: [],
    permissions: ['ept:authorization', 'ept:token', 'gt:authorization_code', 'rst:code'],
    requirements: [],
    settings: {},
    properties: {},
    hasClientSecret: true,
    sessionBound,
    creationTime: '2026-05-01T09:00:00Z',
  };
}

describe('OpenApplicationEditDialog', () => {
  let fixture: ComponentFixture<HostComponent>;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      imports: [HostComponent],
      // prettier-ignore
      providers: [
                provideZonelessChangeDetection(),
                //#if (IncludeLocalization)
                ...provideTranslocoTesting(['en']),
                //#endif
            ],
    });

    fixture = TestBed.createComponent(HostComponent);
    await fixture.whenStable();
  });

  afterEach(() => fixture.destroy());

  function dialog(): OpenApplicationEditDialog {
    return fixture.debugElement.children[0].componentInstance as OpenApplicationEditDialog;
  }

  /** 新建的第一步；选完才出现表单。 */
  async function chooseKind(kind: 'server' | 'spa' | 'native'): Promise<void> {
    document.querySelector<HTMLButtonElement>(`[data-kind="${kind}"]`)!.click();
    await fixture.whenStable();
    await expect.poll(() => document.getElementById('application-client-id')).not.toBeNull();
    await expect.poll(() => document.querySelector('[data-kind]')).toBeNull();
  }

  async function edit(application: OpenApplicationOutputDto): Promise<void> {
    fixture.componentInstance.application.set(application);
    await fixture.whenStable();
  }

  async function typeClientId(value: string): Promise<void> {
    const input = document.getElementById('application-client-id') as HTMLInputElement;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await fixture.whenStable();
  }

  async function toggleSessionBound(): Promise<void> {
    document.getElementById('application-session-bound')!.click();
    await fixture.whenStable();
  }

  // 开关的标签经 for 关联到开关本身（点标签即切换、读屏读出名称），说明与它同属一个字段
  it('labels and describes the session binding switch', async () => {
    await chooseKind('spa');
    const label = document.querySelector('label[for="application-session-bound"]');
    expect(label).not.toBeNull();
    const field = label!.closest('[hlmField]')!;
    expect(field.contains(document.getElementById('application-session-bound'))).toBe(true);

    const description = field.querySelector('[hlmFieldDescription]')?.textContent?.trim();
    //#if (IncludeLocalization)
    // 测试不装词条，缺失的键原样渲染：正好能看出读的是哪一条
    expect(description).toBe('openApp.sessionBound.hint');
    //#else
    expect(description).toMatch(/^Authorization codes and refresh tokens stop working/);
    //#endif
    // 读屏软件聚焦开关时连同说明一起读
    const describedBy = field.querySelector('[role="switch"]')?.getAttribute('aria-describedby');
    expect(describedBy).toBeTruthy();
    expect(document.getElementById(describedBy!)?.textContent?.trim()).toBe(description);
  });

  it('suggests the actual BFF callbacks only when their lists are empty', async () => {
    await chooseKind('server');
    dialog().applicationForm.homeUrl().value.set('https://orders.test/base/');
    dialog().suggestCallbacks();
    expect(dialog().applicationForm.redirectUris().value()).toEqual([
      'https://orders.test/base/api/v1/auth/signin',
    ]);
    expect(dialog().applicationForm.postLogoutRedirectUris().value()).toEqual([
      'https://orders.test/base/api/v1/auth/signout',
    ]);
    dialog().applicationForm.homeUrl().value.set('https://other.test/');
    dialog().suggestCallbacks();
    expect(dialog().applicationForm.redirectUris().value()).toEqual([
      'https://orders.test/base/api/v1/auth/signin',
    ]);
    expect(dialog().applicationForm.postLogoutRedirectUris().value()).toEqual([
      'https://orders.test/base/api/v1/auth/signout',
    ]);
  });

  it('requires a valid home URL only when the application is shown in the switcher', async () => {
    await chooseKind('server');
    expect(dialog().applicationForm.homeUrl().valid()).toBe(true);
    dialog().setShowInSwitcher(true);
    expect(dialog().applicationForm.homeUrl().invalid()).toBe(true);
    for (const value of ['/relative', 'http://orders.test/', 'https://bad host.test/']) {
      dialog().applicationForm.homeUrl().value.set(value);
      expect(dialog().applicationForm.homeUrl().invalid()).toBe(true);
    }
    dialog().applicationForm.homeUrl().value.set('https://orders.test/');
    expect(dialog().applicationForm.homeUrl().valid()).toBe(true);
    await typeClientId('orders');
    await dialog().save();
    expect(fixture.componentInstance.saved).toContainEqual(
      expect.objectContaining({ homeUrl: 'https://orders.test/', showInSwitcher: true }),
    );
  });

  for (const { kind, type } of [
    {
      kind: 'server' as const,
      type: { applicationType: 'web', clientType: 'confidential', sessionBound: true },
    },
    {
      kind: 'spa' as const,
      type: { applicationType: 'web', clientType: 'public', sessionBound: true },
    },
    {
      kind: 'native' as const,
      type: { applicationType: 'native', clientType: 'public', sessionBound: false },
    },
  ]) {
    it(`derives the client type, grants and PKCE from the ${kind} kind`, async () => {
      await chooseKind(kind);
      await typeClientId('portal');
      await dialog().save();

      expect(fixture.componentInstance.saved).toEqual([
        expect.objectContaining({
          clientId: 'portal',
          ...type,
          requirements: ['ft:pkce'],
          permissions: [
            'ept:authorization',
            'ept:end_session',
            'ept:token',
            'gt:authorization_code',
            'gt:refresh_token',
            'rst:code',
            'scp:openid',
            'scp:profile',
            'scp:email',
            'scp:roles',
            'scp:offline_access',
          ],
        }),
      ]);
      expect(!!document.getElementById('application-home-url')).toBe(kind !== 'native');
    });
  }

  // 只有服务端 Web 应用（BFF）的回调地址能由首页推出来
  it('does not suggest BFF callbacks for a single-page app', async () => {
    await chooseKind('spa');
    dialog().applicationForm.homeUrl().value.set('https://orders.test/');
    dialog().suggestCallbacks();
    expect(dialog().applicationForm.redirectUris().value()).toEqual([]);
  });

  it('keeps the input when going back and resets kind-specific fields when the kind changes', async () => {
    const back = async () => {
      document
        .querySelector<HTMLButtonElement>('[data-testid="application-dialog-secondary"]')!
        .click();
      await fixture.whenStable();
      await expect.poll(() => document.querySelector('[data-kind]')).not.toBeNull();
    };
    await chooseKind('server');
    // 从第一个字段填起，不落在标题旁的说明图标上
    await expect.poll(() => document.activeElement?.id).toBe('application-display-name');
    await typeClientId('portal');
    dialog().applicationForm.homeUrl().value.set('https://orders.test/');
    dialog().suggestCallbacks();
    await back();
    expect(fixture.componentInstance.visible()).toBe(true);
    await chooseKind('server');
    expect(dialog().applicationForm.redirectUris().value()).toHaveLength(1);

    await back();
    await chooseKind('native');
    await dialog().save();
    expect(fixture.componentInstance.saved).toEqual([
      expect.objectContaining({
        clientId: 'portal',
        homeUrl: '',
        applicationType: 'native',
        redirectUris: [],
        postLogoutRedirectUris: [],
      }),
    ]);
  });

  // 还没点「添加」的地址只在输入框里，弹窗交接会销毁输入框
  it('keeps a callback that was typed but not added when going back', async () => {
    const typed = 'https://orders.test/callback';
    await chooseKind('spa');
    await userEvent.fill(document.getElementById('application-redirect-uri')!, typed);
    const secondary = () =>
      document.querySelector<HTMLButtonElement>('[data-testid="application-dialog-secondary"]')!;
    secondary().click();
    await expect.poll(() => document.querySelector('[data-kind]')).not.toBeNull();
    await chooseKind('spa');
    const draft = () =>
      (document.getElementById('application-redirect-uri') as HTMLInputElement).value;
    expect(draft()).toBe(typed);

    secondary().click();
    await expect.poll(() => document.querySelector('[data-kind]')).not.toBeNull();
    await chooseKind('native');
    expect(draft()).toBe('');
  });

  it('returns focus to the page entry after the hand-over between dialogs', async () => {
    fixture.componentInstance.visible.set(false);
    await fixture.whenStable();
    await expect.poll(() => document.querySelector('[role="dialog"]')).toBeNull();
    const entry = document.createElement('button');
    document.body.append(entry);
    try {
      entry.focus();
      fixture.componentInstance.visible.set(true);
      await fixture.whenStable();
      await chooseKind('spa');
      await expect.poll(() => document.activeElement?.id).toBe('application-display-name');
      fixture.componentInstance.visible.set(false);
      await fixture.whenStable();
      await expect.poll(() => document.activeElement).toBe(entry);
    } finally {
      entry.remove();
    }
  });

  it('describes the kind only when the registered grants match it', async () => {
    const hint = () => document.querySelector('[data-testid="info-hint"]');
    const common = registered(true).permissions;
    await edit({ ...registered(true), permissions: [...common, 'gt:refresh_token'] });
    expect(hint()).not.toBeNull();
    await edit({ ...registered(true), permissions: ['gt:custom'] });
    expect(hint()).toBeNull();
  });

  it('does not add callbacks when an unchanged home URL loses focus', async () => {
    await edit({ ...registered(true), homeUrl: 'https://bff.example.test/' });
    dialog().suggestCallbacks();
    expect(dialog().applicationForm.postLogoutRedirectUris().value()).toEqual([]);
    dialog().applicationForm.homeUrl().value.set('https://new.example.test/');
    dialog().suggestCallbacks();
    expect(dialog().applicationForm.postLogoutRedirectUris().value()).toHaveLength(1);
  });

  it('keeps the registered choice when editing instead of resetting it', async () => {
    await edit(registered(false));
    dialog().save();

    expect(fixture.componentInstance.saved).toEqual([
      expect.objectContaining({ sessionBound: false }),
    ]);
  });

  it('requires an explicit choice for applications registered before session binding', async () => {
    await edit(registered());
    expect(document.querySelector('[data-testid="session-bound-unset"]')).not.toBeNull();

    dialog().save();
    expect(fixture.componentInstance.saved).toEqual([]);

    await toggleSessionBound();
    expect(document.querySelector('[data-testid="session-bound-unset"]')).toBeNull();
    dialog().save();
    expect(fixture.componentInstance.saved).toEqual([
      expect.objectContaining({ sessionBound: true }),
    ]);
  });

  function scopeNames(): string[] {
    return Array.from(
      document.querySelectorAll('[data-testid="application-scopes"] label .font-mono'),
      (item) => item.textContent?.trim() ?? '',
    );
  }

  function scopeCheckbox(name: string): HTMLElement {
    const label = Array.from(
      document.querySelectorAll<HTMLLabelElement>('[data-testid="application-scopes"] label'),
    ).find((item) => item.querySelector('.font-mono')?.textContent?.trim() === name);
    expect(label, `Scope ${name}`).toBeDefined();
    return document.getElementById(label!.htmlFor)!;
  }

  // 机器客户端在单独的页签维护；协议授权由类型决定，只列可用范围
  it('lists scopes only, without machine or protocol grants', async () => {
    await chooseKind('server');
    expect(scopeNames()).toEqual(
      expect.arrayContaining(['openid', 'identity-api', 'offline_access']),
    );
    expect(scopeNames().filter((name) => /^(ept|gt|rst|aud):/.test(name))).toEqual([]);
  });

  it('keeps special grants of a registered application and only completes PKCE', async () => {
    const granted = ['ept:authorization', 'ept:device_authorization', 'gt:custom', 'scp:openid'];
    await edit({ ...registered(true), permissions: granted, requirements: ['ft:custom'] });
    expect(document.querySelector('[data-kind]')).toBeNull();
    //#if (IncludeLocalization)
    expect(document.querySelector('[data-testid="application-kind"]')!.textContent).toContain(
      'openApp.kind.server',
    );
    //#else
    expect(document.querySelector('[data-testid="application-kind"]')!.textContent).toContain(
      'Server-side web app',
    );
    //#endif
    await userEvent.click(scopeCheckbox('identity-api'));
    await dialog().save();
    expect(fixture.componentInstance.saved).toEqual([
      expect.objectContaining({
        applicationType: 'web',
        clientType: 'confidential',
        permissions: [...granted, 'scp:identity-api'],
        requirements: ['ft:custom', 'ft:pkce'],
      }),
    ]);
  });

  // 已停用或已移除的服务 API 不在可选目录里，但已授予的仍显示为选中，保存时原样带回
  it('keeps a granted scope that is no longer offered and lets an administrator remove it', async () => {
    const granted = [...registered(true).permissions, 'scp:legacy.reports', 'scp:identity-api'];
    await edit({ ...registered(true), permissions: granted });
    await dialog().save();
    expect(fixture.componentInstance.saved.at(-1)).toEqual(
      expect.objectContaining({ permissions: granted }),
    );

    expect(scopeCheckbox('legacy.reports').getAttribute('aria-checked')).toBe('true');
    await userEvent.click(scopeCheckbox('legacy.reports'));
    await dialog().save();

    expect(fixture.componentInstance.saved.at(-1)).toEqual(
      expect.objectContaining({
        permissions: granted.filter((permission) => permission !== 'scp:legacy.reports'),
      }),
    );
  });

  it('review R1 keeps failed detail in edit mode and blocks saving until retry', async () => {
    const retry = vi.fn();
    dialog().retry.subscribe(retry);
    fixture.componentInstance.editing.set(true);
    fixture.componentInstance.loadError.set('Detail unavailable');
    await fixture.whenStable();
    expect(document.querySelector('form')).toBeNull();
    expect(document.body.textContent).toContain('Detail unavailable');
    await dialog().save();
    expect(fixture.componentInstance.saved).toEqual([]);
    document.querySelector<HTMLButtonElement>('[role="alert"] button')!.click();
    expect(retry).toHaveBeenCalledOnce();
  });
  it('shows the client id as text when editing', async () => {
    await edit(registered(true));
    expect(document.getElementById('application-client-id')).toBeNull();
    expect(document.querySelector('app-readonly-field dd')!.textContent.trim()).toBe('bff');
  });

  it('review R1 shows failed authorization options with retry and blocks saving', async () => {
    await chooseKind('server');
    // 首次加载：骨架占住范围列表的位置，不在正文末尾放裸 spinner；失败也在这个字段里
    fixture.componentInstance.scopesLoading.set(true);
    await fixture.whenStable();
    const field = document.querySelector('[data-testid="application-scopes"]')!;
    expect(field.querySelector('[data-testid="application-scopes-loading"]')).not.toBeNull();
    expect(document.querySelector('[data-dialog-body] hlm-spinner')).toBeNull();
    fixture.componentInstance.scopesLoading.set(false);
    fixture.componentInstance.scopesError.set('Options unavailable');
    await fixture.whenStable();
    expect(field.querySelector('[role="alert"]')?.textContent).toContain('Options unavailable');
    expect(
      document.querySelector<HTMLButtonElement>('hlm-dialog-footer button[type="submit"]')!
        .disabled,
    ).toBe(true);
    await dialog().save();
    expect(fixture.componentInstance.saved).toEqual([]);
  });

  it('review R1 normalizes application identifiers and focuses local and server errors', async () => {
    await chooseKind('server');
    await renderSubmission(fixture, () => dialog().save());
    expect(document.activeElement?.id).toBe('application-client-id');
    dialog().applicationForm.sessionBound().value.set(false);
    dialog().applicationForm.clientId().value.set('  browser-client  ');
    dialog().applicationForm.displayName().value.set('  Browser client  ');
    fixture.componentInstance.request = throwError(() => rejectedField('ClientId'));
    await renderSubmission(fixture, () => dialog().save());
    expect(fixture.componentInstance.saved[0]).toMatchObject({
      clientId: 'browser-client',
      displayName: 'Browser client',
    });
    expect(document.activeElement?.id).toBe('application-client-id');
  });
});
//#endif
