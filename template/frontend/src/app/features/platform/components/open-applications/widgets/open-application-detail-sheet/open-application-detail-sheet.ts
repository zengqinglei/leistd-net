import { ChangeDetectionStrategy, Component, computed, inject, input, output } from '@angular/core';
//#if (IncludeLocalization)
import { TranslocoDirective } from '@jsverse/transloco';
//#endif
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucidePencil } from '@ng-icons/lucide';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmSheetImports } from '@spartan-ng/helm/sheet';

import { AccountPreferencesService } from '../../../../../../core/services/account-preferences-service';
import { CopyableId } from '../../../../../../shared/components/copyable-id/copyable-id';
import { DialogLoading } from '../../../../../../shared/components/dialog-loading/dialog-loading';
import { AppDate } from '../../../../../../shared/pipes/app-date-pipe';
//#if (!IncludeLocalization)
import { englishText } from '../../../../../../shared/utils/english-text';
//#endif
import { OpenApplicationOutputDto } from '../../../../dtos/open-application.dto';

/**
 * 开放应用只读详情（右侧 Sheet，窄屏占满）：能看列表就能看全部登记内容，没有修改权限时只少「编辑」。
 * 打开与关闭由父页面按查询参数 `application` 驱动，`closed` 在退场结束后发出。
 */
@Component({
  selector: 'app-open-application-detail-sheet',
  // prettier-ignore
  imports: [
    NgIcon,
    HlmBadge,
    HlmButton,
    CopyableId,
    DialogLoading,
    AppDate,
    ...HlmSheetImports,
    //#if (IncludeLocalization)
    TranslocoDirective,
    //#endif
  ],
  providers: [provideIcons({ lucidePencil })],
  templateUrl: './open-application-detail-sheet.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OpenApplicationDetailSheet {
  private readonly accountPreferences = inject(AccountPreferencesService);
  protected readonly displayTimeZone = this.accountPreferences.timeZone;
  protected readonly displayLocale = this.accountPreferences.displayLocale;
  //#if (!IncludeLocalization)
  protected readonly t = englishText(ENGLISH);
  //#endif

  readonly open = input(false);
  readonly application = input<OpenApplicationOutputDto | null>(null);
  readonly loadError = input<string | null>(null);
  readonly canUpdate = input(false);
  readonly closed = output<void>();
  readonly reload = output<void>();
  readonly edit = output<string>();

  protected readonly hasPkce = computed(
    () => this.application()?.requirements.includes('ft:pkce') ?? false,
  );
}
//#if (!IncludeLocalization)

/** 不含本地化时的界面文案，与 `en.json` 同步。 */
const ENGLISH: Record<string, string> = {
  'common.close': 'Close',
  'common.edit': 'Edit',
  'common.retry': 'Retry',
  'openApp.appType.native': 'Desktop/Native',
  'openApp.appType.web': 'Web',
  'openApp.clientType.confidentialLabel': 'Confidential',
  'openApp.clientType.publicLabel': 'Public',
  'openApp.detail.sessionBoundUnset': 'Not set',
  'openApp.detail.title': 'Open application details',
  'openApp.field.applicationType': 'Application type',
  'openApp.field.clientType': 'Client type',
  'openApp.field.homeUrl': 'Home URL',
  'openApp.field.postLogoutRedirectUris': 'Post Logout Redirect URIs',
  'openApp.field.redirectUris': 'Redirect URIs',
  'openApp.field.showInSwitcher': 'Show in system switcher',
  'openApp.permission.notConfigured': 'Not configured',
  'openApp.postLogoutUri.empty': 'No Post Logout Redirect URI configured yet',
  'openApp.redirectUri.empty': 'No Redirect URI configured yet',
  'openApp.secret.copyClientId': 'Copy Client ID',
  'openApp.section.authorization': 'Authorization capabilities',
  'openApp.serviceApi.no': 'No',
  'openApp.serviceApi.yes': 'Yes',
  'openApp.sessionBound.title': 'Bound to the sign-in session',
  'openApp.table.colCreatedAt': 'Created at',
  'openApp.table.colSecurity': 'Security',
  'openApp.table.noPkce': 'No PKCE',
  'openApp.table.noSecret': 'No secret',
  'openApp.table.secretSet': 'Secret set',
};
//#endif
