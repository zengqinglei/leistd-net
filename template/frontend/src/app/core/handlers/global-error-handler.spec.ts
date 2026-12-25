import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { toast } from '@spartan-ng/brain/sonner';

import { ApplicationHttpError } from '../errors/application-http-error';
//#if (IncludeLocalization)
import { provideTranslocoTesting } from '../i18n/transloco.testing';
//#endif
import { FullPageNavigationService } from '../routing/full-page-navigation-service';
import { GlobalErrorHandler } from './global-error-handler';

describe('GlobalErrorHandler', () => {
  let handler: GlobalErrorHandler;
  let reload: ReturnType<typeof vi.fn>;
  let errorToast: ReturnType<typeof vi.spyOn>;
  let consoleError: ReturnType<typeof vi.spyOn>;
  let consoleWarn: ReturnType<typeof vi.spyOn>;

  beforeEach(() => {
    reload = vi.fn();
    TestBed.configureTestingModule({
      // prettier-ignore
      providers: [
        GlobalErrorHandler,
        { provide: FullPageNavigationService, useValue: { reload } },
        //#if (IncludeLocalization)
        ...provideTranslocoTesting(['en']),
        //#endif
      ],
    });
    handler = TestBed.inject(GlobalErrorHandler);
    errorToast = vi.spyOn(toast, 'error').mockImplementation(() => '');
    consoleError = vi.spyOn(console, 'error').mockImplementation(() => undefined);
    consoleWarn = vi.spyOn(console, 'warn').mockImplementation(() => undefined);
  });

  // 拦截器归一化后的 HTTP 错误由发起操作的 feature 负责反馈；没被捕获而到达这里是预期情况
  it('ignores a normalized http error silently', () => {
    handler.handleError(
      ApplicationHttpError.from(new HttpErrorResponse({ status: 409, url: '/api/v1/users' })),
    );

    expect(errorToast).not.toHaveBeenCalled();
    expect(consoleError).not.toHaveBeenCalled();
    expect(consoleWarn).not.toHaveBeenCalled();
  });

  it('reports a raw http error as a bypassed interceptor chain without a toast', () => {
    handler.handleError(new HttpErrorResponse({ status: 500, url: 'https://other.example.com' }));

    expect(errorToast).not.toHaveBeenCalled();
    expect(consoleWarn).toHaveBeenCalledTimes(1);
  });

  it.each([new Error('boom'), 'boom'])(
    'keeps the technical message of %s in the console only',
    (thrown) => {
      handler.handleError(thrown);

      expect(consoleError).toHaveBeenCalledWith(expect.any(String), thrown);
      expect(errorToast).toHaveBeenCalledOnce();
      expect(JSON.stringify(errorToast.mock.calls[0])).not.toContain('boom');
    },
  );

  it('offers a page refresh when a code chunk fails to load', () => {
    handler.handleError(
      new TypeError('Failed to fetch dynamically imported module: http://localhost/chunk-OLD.js'),
    );

    const options = errorToast.mock.calls[0][1] as { action: { onClick: () => void } };
    expect(JSON.stringify(errorToast.mock.calls[0])).not.toContain('chunk-OLD');
    expect(reload).not.toHaveBeenCalled();
    options.action.onClick();
    expect(reload).toHaveBeenCalledOnce();
  });
});
