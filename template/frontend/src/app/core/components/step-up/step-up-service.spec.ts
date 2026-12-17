import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { defer, of, throwError } from 'rxjs';

//#if (IncludeLocalization)
import { provideTranslocoTesting } from '../../i18n/transloco.testing';
//#endif
import { EntryRouteService } from '../../routing/entry-route-service';
import { FullPageNavigationService } from '../../routing/full-page-navigation-service';
import { STEP_UP_CHANNEL, StepUpService } from './step-up-service';

import type { Mock } from 'vitest';

//#if (IncludeLocalization)
const VERIFY = 'stepUp.verify';
const REOPEN = 'stepUp.reopen';
const CANCEL = 'common.cancel';
//#else
const VERIFY = 'Verify';
const REOPEN = 'Reopen';
const CANCEL = 'Cancel';
//#endif
const VERIFICATION_URL = '/api/v1/auth/login?stepUp=true&returnUrl=/auth/step-up-complete';

/** 经服务真实打开 `StepUpDialog`，同时覆盖对话框本身：按钮、验证标签页与 BroadcastChannel 完成。 */
describe('StepUpService', () => {
  let service: StepUpService;
  let open: Mock;
  let assign: Mock;

  beforeEach(() => {
    open = vi.spyOn(window, 'open').mockReturnValue({} as Window) as unknown as Mock;
    assign = vi.fn();
    TestBed.configureTestingModule({
      // prettier-ignore
      providers: [
        provideZonelessChangeDetection(),
        provideRouter([]),
        { provide: FullPageNavigationService, useValue: { assign } },
        { provide: EntryRouteService, useValue: { url: () => '/platform/users?page=2' } },
        //#if (IncludeLocalization)
        ...provideTranslocoTesting(['en']),
        //#endif
      ],
    });
    service = TestBed.inject(StepUpService);
  });

  afterEach(async () => {
    document.querySelectorAll<HTMLButtonElement>('[role="dialog"] button').forEach((button) => {
      if (button.textContent?.trim() === CANCEL) button.click();
    });
    await vi.waitFor(() => expect(document.querySelector('[role="dialog"]')).toBeNull());
    vi.restoreAllMocks();
  });

  async function openedDialog(): Promise<HTMLElement> {
    await vi.waitFor(() => expect(document.querySelector('[role="dialog"]')).not.toBeNull());
    return document.querySelector<HTMLElement>('[role="dialog"]')!;
  }

  async function button(text: string): Promise<HTMLButtonElement> {
    const dialog = await openedDialog();
    let found: HTMLButtonElement | undefined;
    await vi.waitFor(() => {
      found = Array.from(dialog.querySelectorAll('button')).find(
        (candidate) => candidate.textContent?.trim() === text,
      );
      expect(found).toBeDefined();
    });
    return found!;
  }

  function complete(): void {
    const channel = new BroadcastChannel(STEP_UP_CHANNEL);
    channel.postMessage('completed');
    channel.close();
  }

  it('shares one verification across concurrent requests and retries each once', async () => {
    const original = new Error('step-up required');
    const retries = [vi.fn(() => of('first')), vi.fn(() => of('second'))];
    const results = retries.map(
      (retry) =>
        new Promise((resolve, reject) =>
          service
            .retryAfterVerification(original, retry)
            .subscribe({ next: resolve, error: reject }),
        ),
    );

    (await button(VERIFY)).click();
    expect(open).toHaveBeenCalledExactlyOnceWith(VERIFICATION_URL, STEP_UP_CHANNEL);
    await button(REOPEN);
    expect(document.querySelectorAll('[role="dialog"]')).toHaveLength(1);
    complete();

    await expect(Promise.all(results)).resolves.toEqual(['first', 'second']);
    expect(retries[0]).toHaveBeenCalledOnce();
    expect(retries[1]).toHaveBeenCalledOnce();
    await vi.waitFor(() => expect(document.querySelector('[role="dialog"]')).toBeNull());
  });

  it('hands a rejected retry back to the caller', async () => {
    const rejected = new Error('still forbidden');
    const result = new Promise((resolve, reject) =>
      service
        .retryAfterVerification(new Error('original'), () =>
          defer(() => throwError(() => rejected)),
        )
        .subscribe({ next: resolve, error: reject }),
    );
    await openedDialog();
    complete();

    await expect(result).rejects.toBe(rejected);
  });

  it('propagates the original error when the user cancels', async () => {
    const original = new Error('step-up required');
    const retry = vi.fn(() => of('never'));
    const result = new Promise((resolve, reject) =>
      service.retryAfterVerification(original, retry).subscribe({ next: resolve, error: reject }),
    );

    (await button(CANCEL)).click();

    await expect(result).rejects.toBe(original);
    expect(retry).not.toHaveBeenCalled();
  });

  it('falls back to a full-page verification returning to the current page when the new tab is blocked', async () => {
    open.mockReturnValue(null);
    service.verify().subscribe();

    (await button(VERIFY)).click();

    expect(assign).toHaveBeenCalledExactlyOnceWith(
      `/api/v1/auth/login?stepUp=true&returnUrl=${encodeURIComponent('/platform/users?page=2')}`,
    );
    // 整页跳转之前对话框保持原样，按钮仍是「验证」
    await button(VERIFY);
  });

  it('carries the rejected maxAge to the new tab and the full-page fallback', async () => {
    service.verify(120).subscribe();

    (await button(VERIFY)).click();
    expect(open).toHaveBeenCalledExactlyOnceWith(`${VERIFICATION_URL}&maxAge=120`, STEP_UP_CHANNEL);

    open.mockReturnValue(null);
    (await button(REOPEN)).click();
    expect(assign).toHaveBeenCalledExactlyOnceWith(
      `/api/v1/auth/login?stepUp=true&returnUrl=${encodeURIComponent('/platform/users?page=2')}&maxAge=120`,
    );
  });

  it('uses the strictest maxAge among concurrent requests', async () => {
    service.verify(300).subscribe();
    service.verify().subscribe();
    service.verify(60).subscribe();

    (await button(VERIFY)).click();

    expect(open).toHaveBeenCalledExactlyOnceWith(`${VERIFICATION_URL}&maxAge=60`, STEP_UP_CHANNEL);
  });

  it('does not carry a previous maxAge into the next verification', async () => {
    service.verify(60).subscribe();
    (await button(CANCEL)).click();
    await vi.waitFor(() => expect(document.querySelector('[role="dialog"]')).toBeNull());

    service.verify().subscribe();
    (await button(VERIFY)).click();

    expect(open).toHaveBeenCalledExactlyOnceWith(VERIFICATION_URL, STEP_UP_CHANNEL);
  });
});
