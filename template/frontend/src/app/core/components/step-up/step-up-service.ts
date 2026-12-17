import { DOCUMENT } from '@angular/common';
import { inject, Injectable } from '@angular/core';
import { HlmDialogService } from '@spartan-ng/helm/dialog';
import { Observable, share, switchMap, throwError } from 'rxjs';

import { EntryRouteService } from '../../routing/entry-route-service';
import { FullPageNavigationService } from '../../routing/full-page-navigation-service';
import { StepUpContext, StepUpDialog } from './step-up-dialog';

/** 新标签页完成验证后，回调页经这个频道通知发起页。 */
export const STEP_UP_CHANNEL = 'step-up';

const VERIFICATION_URL = '/api/v1/auth/login?stepUp=true&returnUrl=/auth/step-up-complete';

/**
 * 二次验证（step-up）：服务端以 `Security:StepUpRequired` 拒绝时，由 HTTP 错误拦截器交到这里。
 * 是否需要验证只由服务端判定，前端不预检；判定发生在授权阶段、业务代码还没执行，因此验证完成后可以安全地重发。
 *
 * 并发被拒的请求共用同一次验证，完成后各自重发一次；本人取消时原错误照常交回调用方。
 * 验证在新标签页里完成，当前页面与表单状态不动；完成后回调页自行关闭。新标签页被拦截时退回整页跳转，原请求由本人重做。
 * 验证入口带上被拒响应给出的有效期（`maxAge`，秒），作为这次登录的 `max_age`；并发请求取其中最严的一个。
 */
@Injectable({ providedIn: 'root' })
export class StepUpService {
  private readonly dialog = inject(HlmDialogService);
  private readonly document = inject(DOCUMENT);
  private readonly entryRoute = inject(EntryRouteService);
  private readonly fullPage = inject(FullPageNavigationService);
  private verification: Observable<boolean> | null = null;
  /** 本次验证等待中的请求里最小的 `maxAge`；都没有时由登录入口取默认值。 */
  private maxAge: number | undefined;

  /** 等本人完成验证后重发一次；取消时抛出原错误。`maxAge` 是被拒响应给出的有效期（秒）。 */
  retryAfterVerification<T>(
    error: unknown,
    retry: () => Observable<T>,
    maxAge?: number,
  ): Observable<T> {
    return this.verify(maxAge).pipe(
      switchMap((done) => (done ? retry() : throwError(() => error))),
    );
  }

  /**
   * 打开「确认是你本人」并等待结果（完成为 true、取消为 false）；同一时刻只有一次验证，
   * 并发被拒的请求共用它，验证入口取其中最小的 `maxAge`。
   */
  verify(maxAge?: number): Observable<boolean> {
    if (maxAge !== undefined) {
      this.maxAge = this.maxAge === undefined ? maxAge : Math.min(this.maxAge, maxAge);
    }
    this.verification ??= new Observable<boolean>((subscriber) => {
      const channel = new BroadcastChannel(STEP_UP_CHANNEL);
      const dialogRef = this.dialog.open<boolean, StepUpContext>(StepUpDialog, {
        context: { openVerification: () => this.openVerification() },
        showCloseButton: false,
        closeOnOutsidePointerEvents: false,
        contentClass: 'sm:max-w-md',
      });
      channel.onmessage = () => dialogRef.close(true);
      const closed = dialogRef.closed$.subscribe((result) => {
        this.reset();
        subscriber.next(result === true);
        subscriber.complete();
      });
      return () => {
        closed.unsubscribe();
        channel.close();
        // 等待的请求都已取消：收起对话框
        if (dialogRef.open) dialogRef.forceClose();
        this.reset();
      };
    }).pipe(share());
    return this.verification;
  }

  private reset(): void {
    this.verification = null;
    this.maxAge = undefined;
  }

  private openVerification(): boolean {
    const maxAgeParam = this.maxAge === undefined ? '' : `&maxAge=${this.maxAge}`;
    // 命名标签页：重复点击复用同一个标签；不加 noopener，回调页才能 window.close() 关闭自己
    if (this.document.defaultView?.open(VERIFICATION_URL + maxAgeParam, STEP_UP_CHANNEL)) {
      return true;
    }
    // 新标签页被浏览器拦截：整页去验证，完成后回到当前页面
    this.fullPage.assign(
      `/api/v1/auth/login?stepUp=true&returnUrl=${encodeURIComponent(this.entryRoute.url(true))}${maxAgeParam}`,
    );
    return false;
  }
}
