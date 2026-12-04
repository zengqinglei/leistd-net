import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
//#if (IncludeLocalization)
import { TranslocoDirective } from '@jsverse/transloco';
//#endif
import { BrnDialogRef, injectBrnDialogContext } from '@spartan-ng/brain/dialog';
import { HlmButton } from '@spartan-ng/helm/button';
import {
  HlmDialogDescription,
  HlmDialogFooter,
  HlmDialogHeader,
  HlmDialogTitle,
} from '@spartan-ng/helm/dialog';
//#if (!IncludeLocalization)

import { englishText } from '../../../shared/utils/english-text';
//#endif

/** 二次验证对话框的上下文（由 StepUpService 传入）。 */
export interface StepUpContext {
  /** 打开验证小窗，须在点击里同步调用；返回 false 表示小窗被拦截、已改为整页跳转。 */
  openVerification: () => boolean;
}

/**
 * 「确认是你本人」：服务端要求近期完成多因素认证时由 StepUpService 打开。验证在认证中心的小窗里完成，
 * 当前页面与表单状态不动；完成后由服务关闭本框（结果为 true），本人取消时结果为 false。
 */
@Component({
  selector: 'app-step-up-dialog',
  // prettier-ignore
  imports: [HlmButton, HlmDialogDescription, HlmDialogFooter, HlmDialogHeader, HlmDialogTitle,
    //#if (IncludeLocalization)
    TranslocoDirective,
    //#endif
  ],
  host: { class: 'flex min-h-0 flex-col gap-(--dialog-padding)' },
  templateUrl: './step-up-dialog.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StepUpDialog {
  private readonly context = injectBrnDialogContext<StepUpContext>();
  private readonly dialogRef = inject<BrnDialogRef<boolean>>(BrnDialogRef);
  /** 小窗已打开，等待验证完成。 */
  protected readonly waiting = signal(false);
  //#if (!IncludeLocalization)
  protected readonly t = englishText(ENGLISH);
  //#endif

  protected verify(): void {
    if (this.context.openVerification()) {
      this.waiting.set(true);
    }
  }

  protected cancel(): void {
    this.dialogRef.close(false);
  }
}
//#if (!IncludeLocalization)

const ENGLISH: Record<string, string> = {
  'stepUp.title': 'Confirm it is you',
  'stepUp.description':
    'This action requires you to verify your identity again. Verification opens in a new window and this page stays as it is.',
  'stepUp.waiting':
    'Finish verifying in the new window. This page continues automatically once you are done.',
  'stepUp.verify': 'Verify',
  'stepUp.reopen': 'Reopen',
  'common.cancel': 'Cancel',
};
//#endif
