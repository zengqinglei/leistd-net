import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  output,
  signal,
} from '@angular/core';
//#if (IncludeLocalization)
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
//#endif
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideShieldCheck, lucideTriangleAlert } from '@ng-icons/lucide';
import { toast } from '@spartan-ng/brain/sonner';
import { HlmAlertImports } from '@spartan-ng/helm/alert';
import { HlmBadge } from '@spartan-ng/helm/badge';
import { HlmButton } from '@spartan-ng/helm/button';
import { HlmSkeleton } from '@spartan-ng/helm/skeleton';
import { HlmSpinner } from '@spartan-ng/helm/spinner';
import { finalize } from 'rxjs/operators';

import { ReauthenticateDialog } from '../../../../core/components/reauthenticate-dialog/reauthenticate-dialog';
import { injectReauthentication } from '../../../../core/components/reauthenticate-dialog/reauthentication';
import { applicationErrorMessage } from '../../../../core/errors/application-http-error';
import { ConfirmService } from '../../../../core/feedback/confirm-service';
import { AuthService } from '../../../../core/services/auth-service';
import { StatusBadge } from '../../../../shared/components/status-badge/status-badge';
import { TwoFactorStatusOutputDto } from '../../../../shared/dtos/account-security.dto';
//#if (!IncludeLocalization)
import { englishText } from '../../../../shared/utils/english-text';
//#endif
import { AccountService } from '../../services/account-service';
import { canChooseDefault } from '../../utils/two-factor-methods';
import { RecoveryCodes } from '../recovery-codes/recovery-codes';
import { TwoFactorSetup } from '../two-factor-setup/two-factor-setup';

type Mode = 'idle' | 'setup' | 'codes' | 'replaceSetup';

/** 剩余恢复码不多于这个数时提醒重新生成。 */
const RECOVERY_CODES_LOW = 3;

/**
 * 「账户与安全」面板的一节：两步验证的启用、换绑、停用与恢复码。启用、换绑与停用都会让本人其他设备退出，
 * 面板据 {@link sessionsChanged} 刷新设备列表。
 *
 * 换绑、停用与重新生成恢复码都要求近期多因素验证：会话不满足时弹出确认身份（验证器丢了可以用恢复码），
 * 验证后原样重发，不在表单里另输验证码。换绑不经过"停用"，组织强制两步验证时同样可用。
 */
@Component({
  selector: 'app-two-factor-settings',
  // prettier-ignore
  imports: [NgIcon,
    ...HlmAlertImports,
    HlmBadge,
    HlmButton,
    HlmSpinner,
    HlmSkeleton,
    ReauthenticateDialog,
    RecoveryCodes,
    StatusBadge,
    TwoFactorSetup,
    //#if (IncludeLocalization)
    TranslocoDirective,
    //#endif
  ],
  providers: [provideIcons({ lucideShieldCheck, lucideTriangleAlert })],
  templateUrl: './two-factor-settings.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TwoFactorSettings {
  private readonly accountService = inject(AccountService);
  private readonly authService = inject(AuthService);
  private readonly confirmService = inject(ConfirmService);
  //#if (IncludeLocalization)
  private readonly transloco = inject(TranslocoService);
  //#else
  protected readonly t = englishText(ENGLISH);
  //#endif

  /** 本人的其他会话被服务端撤销了（启用、停用两步验证时）。 */
  readonly sessionsChanged = output<void>();
  /** 登录默认方式或可用方式变了（设为默认、启用、停用）：面板据此刷新其他各节。 */
  readonly defaultChanged = output<void>();

  /** 停用与重新生成恢复码要求近期多因素：会话不满足时确认身份后重发。 */
  protected readonly reauth = injectReauthentication();
  protected readonly status = signal<TwoFactorStatusOutputDto | null>(null);
  protected readonly loadFailed = signal(false);
  /** 读取在途：无数据时显示骨架，有数据时淡化并标忙。 */
  protected readonly loading = signal(false);
  protected readonly reloading = computed(
    () => this.loading() && this.status() !== null && this.mode() !== 'codes',
  );
  protected readonly mode = signal<Mode>('idle');
  protected readonly codes = signal<string[]>([]);
  /** 停用、重新生成或设为默认在途（含等本人确认）：操作按钮不可用。 */
  protected readonly busy = signal(false);
  /** 身份验证器能用、还有别的方式可选（通行密钥、邮箱验证码）：才有"默认"可言。 */
  protected readonly defaultChoice = computed(() =>
    canChooseDefault(this.status(), 'authenticator'),
  );
  /**
   * 组织要求两步验证、身份验证器又是最后一个独立因子（没有通行密钥）：不能停用。
   */
  protected readonly disableBlocked = computed(() => {
    const status = this.status();
    return !!status?.requiredByPolicy && status.passkeys.length === 0;
  });
  /** 剩余恢复码不多：提醒里带"重新生成"，操作行里就不再重复这个按钮。 */
  protected readonly recoveryCodesLow = computed(() => {
    const status = this.status();
    return !!status?.enabled && status.recoveryCodesLeft <= RECOVERY_CODES_LOW;
  });

  constructor() {
    this.reload();
  }

  /** 重新读取状态；邮箱验证码一节改了默认方式后由面板调用。 */
  reload(): void {
    this.loadFailed.set(false);
    this.loading.set(true);
    this.accountService
      .getTwoFactorStatus()
      .pipe(finalize(() => this.loading.set(false)))
      .subscribe({
        next: (status) => this.status.set(status),
        // 失败一律清空，原位显示失败与重试
        error: () => {
          this.status.set(null);
          this.loadFailed.set(true);
        },
      });
  }

  protected setMode(mode: Mode): void {
    this.mode.set(mode);
  }

  protected onEnabled(codes: string[]): void {
    const replaced = this.mode() === 'replaceSetup';
    this.codes.set(codes);
    // 已有通行密钥时恢复码不变，服务端不发新的：直接回到状态
    this.mode.set(codes.length > 0 ? 'codes' : 'idle');
    this.reload();
    this.refreshCurrentUser();
    this.sessionsChanged.emit();
    this.defaultChanged.emit();
    this.showSuccess(
      replaced ? 'account.twoFactor.replacedToast' : 'account.twoFactor.enabledToast',
    );
  }

  protected finishCodes(): void {
    this.codes.set([]);
    this.setMode('idle');
  }

  /** 停用：先确认后果，再在需要时确认身份；任一步取消都不停用。 */
  protected async disable(): Promise<void> {
    if (this.busy() || this.disableBlocked()) {
      return;
    }
    if (
      !(await this.confirmAction('account.twoFactor.disableConfirm', 'account.twoFactor.turnOff'))
    ) {
      return;
    }
    this.reauth
      .execute(() => this.accountService.disableTwoFactor())
      .pipe(finalize(() => this.busy.set(false)))
      .subscribe({
        next: () => {
          this.reload();
          this.refreshCurrentUser();
          this.sessionsChanged.emit();
          this.defaultChanged.emit();
          this.showSuccess('account.twoFactor.disabledToast');
        },
        error: (error) => this.showError(error),
      });
  }

  /** 重新生成恢复码：旧的一组随即作废，先确认后果。 */
  protected async regenerate(): Promise<void> {
    if (this.busy()) {
      return;
    }
    if (
      !(await this.confirmAction(
        'account.twoFactor.regenerateConfirm',
        'account.twoFactor.confirmRegenerate',
      ))
    ) {
      return;
    }
    this.reauth
      .execute(() => this.accountService.regenerateRecoveryCodes())
      .pipe(finalize(() => this.busy.set(false)))
      .subscribe({
        next: (result) => {
          this.codes.set(result.recoveryCodes);
          this.mode.set('codes');
          this.reload();
        },
        error: (error) => this.showError(error),
      });
  }

  /** 登录时默认先给身份验证器；不增减方式，不要求确认身份。 */
  protected setAsDefault(): void {
    if (this.busy()) {
      return;
    }

    this.busy.set(true);
    this.accountService
      .setPreferredTwoFactorMethod('authenticator')
      .pipe(finalize(() => this.busy.set(false)))
      .subscribe({
        next: () => {
          this.reload();
          this.defaultChanged.emit();
          this.showSuccess('account.twoFactor.defaultToast');
        },
        error: (error) => this.showError(error),
      });
  }

  /** 确认后果；确认时置为在途（由调用方的请求结束时复位），取消时不留在途。 */
  private async confirmAction(message: string, confirmText: string): Promise<boolean> {
    this.busy.set(true);
    const confirmed = await this.confirmService.open({
      //#if (IncludeLocalization)
      message: this.transloco.translate(message),
      confirmText: this.transloco.translate(confirmText),
      //#else
      message: this.t(message),
      confirmText: this.t(confirmText),
      //#endif
      variant: 'destructive',
    });
    if (!confirmed) {
      this.busy.set(false);
    }
    return confirmed;
  }

  // 顶栏等处读的是当前用户上的 isTwoFactorEnabled，跟着刷新
  private refreshCurrentUser(): void {
    this.authService.loadUser().subscribe({ error: () => undefined });
  }

  private showSuccess(key: string): void {
    //#if (IncludeLocalization)
    toast.success(this.transloco.translate(key));
    //#else
    toast.success(this.t(key));
    //#endif
  }

  private showError(error: unknown): void {
    //#if (IncludeLocalization)
    toast.error(this.transloco.translate('common.requestError'), {
      description: applicationErrorMessage(error),
    });
    //#else
    toast.error(this.t('common.requestError'), { description: applicationErrorMessage(error) });
    //#endif
  }
}
//#if (!IncludeLocalization)

/** 不含本地化时的界面文案，与 `en.json` 同步。 */
const ENGLISH: Record<string, string> = {
  'common.requestError': 'Request error',
  'common.retry': 'Retry',
  'account.twoFactor.header': 'Two-factor authentication',
  'account.twoFactor.subtitleOff':
    'Besides your password, sign-in also asks for a code from an authenticator app on your phone.',
  'account.twoFactor.subtitleOn':
    'Sign-in asks for a code from your authenticator app after your password.',
  'account.twoFactor.on': 'On',
  'account.twoFactor.turnOn': 'Turn on',
  'account.twoFactor.turnOff': 'Turn off',
  'account.twoFactor.regenerate': 'Regenerate recovery codes',
  'account.twoFactor.recoveryCodesLeft': '{{count}} unused recovery code(s) left',
  'account.twoFactor.recoveryCodesLow':
    "Only {{count}} recovery code(s) left. Once they run out, you can't sign in if you lose your phone.",
  'account.twoFactor.requiredByPolicy':
    'Your organization requires two-factor authentication, so it cannot be turned off.',
  'account.twoFactor.confirmRegenerate': 'Regenerate',
  'account.twoFactor.disableConfirm':
    'Sign-in will no longer ask for a code from your authenticator app. Other devices will be signed out.',
  'account.twoFactor.regenerateConfirm':
    'A new set of recovery codes will be created. The old ones stop working right away.',
  'account.twoFactor.manageReauthDescription':
    'Changing two-factor authentication changes how you sign in.',
  'account.twoFactor.enabledToast':
    'Two-factor authentication is on. Other devices were signed out.',
  'account.twoFactor.disabledToast':
    'Two-factor authentication is off. Other devices were signed out.',
  'account.twoFactor.loadFailed': "Couldn't load the two-factor status.",
  'account.twoFactor.replace': 'Replace authenticator',
  'account.twoFactor.default': 'Default',
  'account.twoFactor.setDefault': 'Set as default',
  'account.twoFactor.defaultToast': 'Saved. Sign-in will ask for this method first.',
  'account.twoFactor.replacedToast':
    'Authenticator replaced. The old one and its recovery codes no longer work, and other devices were signed out.',
};
//#endif
