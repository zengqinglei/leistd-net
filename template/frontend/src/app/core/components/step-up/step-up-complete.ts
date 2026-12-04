import { DOCUMENT } from '@angular/common';
import { afterNextRender, ChangeDetectionStrategy, Component, inject } from '@angular/core';
//#if (IncludeLocalization)
import { TranslocoDirective } from '@jsverse/transloco';
//#endif
import { NgIcon, provideIcons } from '@ng-icons/core';
import { lucideShieldCheck } from '@ng-icons/lucide';
import { HlmEmptyImports } from '@spartan-ng/helm/empty';

//#if (!IncludeLocalization)
import { englishText } from '../../../shared/utils/english-text';
//#endif
import { STEP_UP_CHANNEL } from './step-up-service';

/**
 * 二次验证小窗的回调页：会话已升为多因素，经 BroadcastChannel 通知发起页重发请求，然后关闭自己。
 * 浏览器不允许关闭时（例如本人把小窗拖成了标签页）留下说明，由本人关闭。
 */
@Component({
  selector: 'app-step-up-complete',
  // prettier-ignore
  imports: [NgIcon, ...HlmEmptyImports,
    //#if (IncludeLocalization)
    TranslocoDirective,
    //#endif
  ],
  providers: [provideIcons({ lucideShieldCheck })],
  templateUrl: './step-up-complete.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StepUpComplete {
  //#if (!IncludeLocalization)
  protected readonly t = englishText(ENGLISH);

  //#endif
  constructor() {
    const view = inject(DOCUMENT).defaultView;
    afterNextRender(() => {
      const channel = new BroadcastChannel(STEP_UP_CHANNEL);
      channel.postMessage('completed');
      channel.close();
      view?.close();
    });
  }
}
//#if (!IncludeLocalization)

const ENGLISH: Record<string, string> = {
  'stepUp.completeTitle': 'Verification complete',
  'stepUp.completeDescription': 'You can close this window and return to the original page.',
};
//#endif
