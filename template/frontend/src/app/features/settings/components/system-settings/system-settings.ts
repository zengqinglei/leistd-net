import { ChangeDetectionStrategy, Component, computed, effect, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, NavigationEnd, Router } from '@angular/router';
//#if (IncludeLocalization)
import { TranslocoDirective, translateObjectSignal, translateSignal } from '@jsverse/transloco';
//#endif
import { provideIcons } from '@ng-icons/core';
import {
  lucideActivity,
  lucideArchive,
  lucideGlobe,
  //#if (ExternalLogin)
  lucideLogIn,
  //#endif
  lucideMail,
  //#if (RemoteTokenAuth)
  lucidePlug,
  //#endif
  lucideSettings,
  lucideShieldCheck,
  lucideUserPlus,
} from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmEmptyImports } from '@spartan-ng/helm/empty';
//#if (ResourceBrowserSession)
import { catchError, EMPTY, filter, map, throwError } from 'rxjs';
//#else
import { filter, map } from 'rxjs';
//#endif

//#if (LocalIdentity)
import { ReauthenticateDialog } from '../../../../core/components/reauthenticate-dialog/reauthenticate-dialog';
import { injectReauthentication } from '../../../../core/components/reauthenticate-dialog/reauthentication';
//#endif
//#if (ResourceBrowserSession)
import { API_ERROR_CODES } from '../../../../core/errors/api-error-codes';
import { ApplicationHttpError } from '../../../../core/errors/application-http-error';
//#endif
import { LayoutService } from '../../../../core/services/layout-service';
import {
  groupPath,
  groupSettings,
  settingsInScope,
} from '../../../../core/settings/setting-groups';
//#if (!IncludeLocalization)
import { englishText } from '../../../../shared/utils/english-text';
//#endif
import {
  SETTING_WRITE_GUARD,
  SettingWriteGuard,
  SettingsPageState,
} from '../../settings-page-state';
import { SettingsPanelLink, SettingsShell } from '../../widgets/settings-shell/settings-shell';

/**
 * 各分组在面板导航上的图标。只影响外观：没登记的分组照样出现，用通用图标。
 * 面板本身由后端分组决定，这里**不是**面板清单。
 */
const GROUP_ICONS: Readonly<Record<string, string>> = {
  Display: 'lucideGlobe',
  Registration: 'lucideUserPlus',
  Security: 'lucideShieldCheck',
  Email: 'lucideMail',
  //#if (ExternalLogin)
  ExternalLogin: 'lucideLogIn',
  //#endif
  Operations: 'lucideActivity',
  //#if (IncludeOperationRecords || IncludeNotifications)
  Retention: 'lucideArchive',
  //#endif
  //#if (RemoteTokenAuth)
  ServiceConnections: 'lucidePlug',
  //#endif
};

/**
 * 系统设置：本租户（或宿主）下所有人的默认值与策略。一个后端分组就是一个面板，名称、顺序与可见性
 * 都来自后端，前端不另列面板清单。
 */
@Component({
  selector: 'app-system-settings',
  providers: [
    SettingsPageState,
    //#if (LocalIdentity || ResourceBrowserSession)
    // 写入要求近期验证（如这组敏感操作二次验证设置本身）时确认身份，验证后重发；本人取消即不写
    { provide: SETTING_WRITE_GUARD, useFactory: () => inject(SystemSettings).writeGuard },
    //#endif
    provideIcons({
      lucideActivity,
      lucideArchive,
      lucideGlobe,
      //#if (ExternalLogin)
      lucideLogIn,
      //#endif
      lucideMail,
      //#if (RemoteTokenAuth)
      lucidePlug,
      //#endif
      lucideSettings,
      lucideShieldCheck,
      lucideUserPlus,
    }),
  ],
  // prettier-ignore
  imports: [
    ...HlmEmptyImports,
    HlmButton,
    //#if (LocalIdentity)
    ReauthenticateDialog,
    //#endif
    SettingsShell,
    //#if (IncludeLocalization)
    TranslocoDirective,
    //#endif
  ],
  templateUrl: './system-settings.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SystemSettings {
  private readonly layoutService = inject(LayoutService);
  private readonly pageState = inject(SettingsPageState);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  //#if (LocalIdentity)
  protected readonly reauth = injectReauthentication();
  /** 各面板的设置写入经此确认身份（见 {@link SETTING_WRITE_GUARD}）。 */
  readonly writeGuard: SettingWriteGuard = (send) => this.reauth.execute(send);
  //#endif
  //#if (ResourceBrowserSession)
  /**
   * 二次验证由全局拦截器完成后重发；本人取消时拦截器交回原来的 `Security:StepUpRequired`，
   * 这里按取消处理（不报错、控件回到原值）。
   */
  readonly writeGuard: SettingWriteGuard = (send) =>
    send().pipe(
      catchError((error: unknown) =>
        error instanceof ApplicationHttpError && error.code === API_ERROR_CODES.stepUpRequired
          ? EMPTY
          : throwError(() => error),
      ),
    );
  //#endif
  //#if (IncludeLocalization)
  /** 各分组的说明：整段取成对象，词条到达与语言切换时随之重算；未登记的分组没有说明。 */
  private readonly groupDescriptions = translateObjectSignal(
    'settings.groupDescriptions',
    {},
    { scope: 'settings' },
  );
  /** 整组都是进程级设置时的说明：生效范围接在面板说明后，延迟放进标题旁的提示。 */
  private readonly hostScopeTexts = translateObjectSignal(
    'settings.hostScope',
    {},
    { scope: 'settings' },
  );
  //#else
  protected readonly t = englishText(ENGLISH);
  //#endif

  protected readonly panels = computed<SettingsPanelLink[]>(() => {
    //#if (IncludeLocalization)
    const descriptions: Readonly<Record<string, string>> = this.groupDescriptions();
    const hostScope: Readonly<Record<string, string>> = this.hostScopeTexts();
    //#else
    const descriptions = GROUP_DESCRIPTIONS;
    const hostScope = HOST_SCOPE;
    //#endif
    return groupSettings(settingsInScope(this.pageState.settings(), 'system')).map((group) => {
      // 进程级设置整个系统共用一份：说清影响谁、多久在所有服务器生效
      const hostOnly = group.settings.every((setting) => setting.allowsHostScope);
      const description = descriptions[group.key] ?? '';
      return {
        path: groupPath(group.key),
        //#if (IncludeLocalization)
        label: group.label,
        //#else
        // 不含本地化时后端不翻译分组名，这里给英文标题；未登记的分组用原值
        label: GROUP_LABELS[group.key] ?? group.label,
        //#endif
        icon: GROUP_ICONS[group.key] ?? 'lucideSettings',
        //#if (IncludeMultiTenancy)
        // 生效范围接在说明后（句首标点由词条给出）；分组没有专属说明时单独成句
        description: hostOnly
          ? description
            ? description + (hostScope['note'] ?? '')
            : (hostScope['standalone'] ?? '')
          : description,
        //#else
        description,
        //#endif
        hint: hostOnly ? hostScope['hint'] : undefined,
      };
    });
  });

  private readonly url = toSignal(
    this.router.events.pipe(
      filter((event): event is NavigationEnd => event instanceof NavigationEnd),
      map((event) => event.urlAfterRedirects),
    ),
    { initialValue: this.router.url },
  );

  protected readonly loading = this.pageState.loading;

  /** 设置已取回、却没有一个可管理的分组（只有系统设置的入口权限）。 */
  protected readonly noPanels = computed(
    () => this.pageState.loaded() && !this.pageState.loadError() && this.panels().length === 0,
  );

  /**
   * 首次加载失败的原因，仅在还没进入任何面板时由本页显示：
   * 带着面板地址进来时，面板自己会显示同一个错误态。
   */
  protected readonly loadError = computed(() => {
    this.url(); // 子路由随导航变化，地址变了要重算
    return this.route.firstChild?.snapshot.paramMap.has('group')
      ? null
      : this.pageState.loadError();
  });

  /** 错误态里的重试：取回后面板导航出现，再按惯例落到第一个面板。 */
  protected reload(): void {
    this.pageState.load();
  }

  constructor() {
    //#if (IncludeLocalization)
    const title = translateSignal('settings.system.title', {}, { scope: 'settings' });
    effect(() => this.layoutService.title.set(title()));
    //#else
    this.layoutService.title.set(this.t('settings.system.title'));
    //#endif

    // 没带面板（直接进 /platform/settings）或带了一个不存在的面板（旧链接、换了上下文）时，
    // 落到第一个面板。面板要等设置取回才知道，所以不能写成路由表里的静态重定向。
    // 一个可管理的分组都没有时，带着面板地址进来（收藏的旧链接）也回到不带面板的地址，空态只由本页给出一份。
    effect(() => {
      const panels = this.panels();
      if (!this.pageState.loaded()) {
        return;
      }

      const current = this.url().split(/[?#]/)[0].split('/').pop();
      if (panels.length === 0) {
        if (this.route.firstChild?.snapshot.paramMap.has('group')) {
          void this.router.navigate(['.'], { relativeTo: this.route, replaceUrl: true });
        }
        return;
      }

      if (!panels.some((panel) => panel.path === current)) {
        void this.router.navigate([panels[0].path], { relativeTo: this.route, replaceUrl: true });
      }
    });
  }
}
//#if (!IncludeLocalization)

/** 不含本地化时各分组的标题，与后端 `en.json` 的 `SettingGroup:*` 同步。 */
const GROUP_LABELS: Readonly<Record<string, string>> = {
  Display: 'Display',
  Registration: 'Registration',
  Security: 'Sign-in & sessions',
  ExternalLogin: 'External sign-in',
  Email: 'Email',
  Notifications: 'Notifications',
  Retention: 'Data retention',
  ServiceConnections: 'Service connections',
  Operations: 'Operations',
  Other: 'Other',
};

/** 不含本地化时各分组的说明，与 `en.json` 的 `groupDescriptions` 同步；未登记的分组没有说明。 */
// prettier-ignore
const GROUP_DESCRIPTIONS: Readonly<Record<string, string>> = {
  Display:
    'Default time zone for everyone here; each person can override it in their preferences. Leave blank to use the deployment default, or follow each device when the deployment sets none',
  //#if (LocalIdentity)
  //#if (ExternalLogin)
  Registration:
    'Whether self sign-up is open (external sign-in can still create accounts), how new accounts are verified and how long codes stay valid',
  //#else
  Registration:
    'Whether self sign-up is open, how new accounts are verified and how long codes stay valid',
  //#endif
  Security:
    'Sign-in lockout, two-factor requirements, how long idle sessions last and step-up verification for sensitive actions',
  //#if (ExternalLogin)
  ExternalLogin:
    'Sign-in with GitHub, Google and other providers: a switch and client credentials for each',
  //#endif
  //#if (Email)
  Email: 'SMTP server and sender used for outgoing mail',
  //#endif
  //#endif
  //#if (IncludeOperationRecords || IncludeNotifications)
  Retention: 'How long expired data is kept before it is cleaned up',
  //#endif
  //#if (RemoteTokenAuth)
  Security: 'Step-up verification for sensitive actions such as managing roles and users',
  ServiceConnections:
    'Machine credentials and address this service uses to call Identity. Leave blank to use the deployment values',
  //#endif
  Operations: 'Log detail, request logging and telemetry export',
};

/** 不含本地化时进程级设置的说明，与 `en.json` 的 `hostScope` 同步。 */
const HOST_SCOPE: Readonly<Record<string, string>> = {
  //#if (IncludeMultiTenancy)
  note: '. Applies to all tenants',
  standalone: 'Applies to all tenants',
  //#endif
  hint: 'One value for the whole system; changes reach every server within about 30 seconds',
};

/** 不含本地化时的界面文案，与 `en.json` 同步。 */
const ENGLISH: Record<string, string> = {
  'settings.system.title': 'System settings',
  'settings.system.description':
    'Defaults and policies for everyone here; each user may override their own preferences',
  'settings.system.empty': 'No settings you can manage',
  'settings.system.emptyHint':
    'Each settings section needs its own permission. Ask an administrator to grant the sections you look after',
  'settings.navigation': 'Settings navigation',
  'settings.openNavigation': 'Open settings navigation',
  'settings.loadFailed': "Couldn't load settings",
  'common.retry': 'Retry',
};
//#endif
