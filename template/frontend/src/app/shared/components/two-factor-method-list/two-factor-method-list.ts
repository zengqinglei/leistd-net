import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  inject,
  input,
  output,
} from '@angular/core';
//#if (IncludeLocalization)
import { TranslocoDirective } from '@jsverse/transloco';
//#endif
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideFingerprint, lucideKeyRound, lucideMail, lucideSmartphone } from '@ng-icons/lucide';
import { HlmButton } from '@spartan-ng/helm/button';

import { TwoFactorMethod } from '../../dtos/auth.dto';
//#if (!IncludeLocalization)
import { englishText } from '../../utils/english-text';
//#endif

const METHOD_ICONS: Record<TwoFactorMethod, string> = {
  passkey: 'lucideFingerprint',
  authenticator: 'lucideSmartphone',
  email: 'lucideMail',
  recoveryCode: 'lucideKeyRound',
};

/**
 * 「换一种验证方式」展开后的方式列表，登录第二步与确认身份框共用：每项图标、名称加一句说明，按传入顺序
 * （系统顺序，恢复码在最后）。列表出现即聚焦第一项，读屏与键盘不会落回页面顶部。
 */
@Component({
  selector: 'app-two-factor-method-list',
  // prettier-ignore
  imports: [HlmButton,
    NgIcon,
    //#if (IncludeLocalization)
    TranslocoDirective,
    //#endif
  ],
  providers: [provideIcons({ lucideFingerprint, lucideKeyRound, lucideMail, lucideSmartphone })],
  templateUrl: './two-factor-method-list.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TwoFactorMethodList {
  protected readonly methodIcons = METHOD_ICONS;
  //#if (!IncludeLocalization)
  protected readonly t = englishText(ENGLISH);
  //#endif

  /** 可以换成的方式。 */
  readonly methods = input.required<readonly TwoFactorMethod[]>();
  /** 邮箱验证码一项说明里显示的脱敏邮箱。 */
  readonly maskedEmail = input<string | null | undefined>(null);
  /** 本人选了其中一种。 */
  readonly selected = output<TwoFactorMethod>();

  constructor() {
    const host = inject<ElementRef<HTMLElement>>(ElementRef);
    afterNextRender(() => host.nativeElement.querySelector('button')?.focus());
  }
}
//#if (!IncludeLocalization)

/** 不含本地化时的界面文案，与 `en.json` 同步。 */
const ENGLISH: Record<string, string> = {
  'common.twoFactorMethods.label': 'Other verification methods',
  'common.twoFactorMethods.passkey.name': 'Passkey',
  'common.twoFactorMethods.passkey.hint': 'Use your fingerprint, face or screen lock',
  'common.twoFactorMethods.authenticator.name': 'Authenticator app',
  'common.twoFactorMethods.authenticator.hint': 'Enter the 6-digit code from the app',
  //#if (Email)
  'common.twoFactorMethods.email.name': 'Email verification code',
  'common.twoFactorMethods.email.hint': 'Send a code to {{email}}',
  //#endif
  'common.twoFactorMethods.recoveryCode.name': 'Recovery code',
  'common.twoFactorMethods.recoveryCode.hint': 'Use one of the codes you saved',
};
//#endif
