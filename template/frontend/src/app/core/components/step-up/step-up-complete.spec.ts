import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';

//#if (IncludeLocalization)
import { provideTranslocoTesting } from '../../i18n/transloco.testing';
//#endif
import { StepUpComplete } from './step-up-complete';
import { STEP_UP_CHANNEL } from './step-up-service';

describe('StepUpComplete', () => {
  it('notifies the opener page through the broadcast channel and closes itself', async () => {
    const close = vi.spyOn(window, 'close').mockImplementation(() => undefined);
    const listener = new BroadcastChannel(STEP_UP_CHANNEL);
    const received = new Promise(
      (resolve) => (listener.onmessage = (event) => resolve(event.data)),
    );
    TestBed.configureTestingModule({
      // prettier-ignore
      providers: [
        provideZonelessChangeDetection(),
        //#if (IncludeLocalization)
        ...provideTranslocoTesting(['en']),
        //#endif
      ],
    });

    const fixture = TestBed.createComponent(StepUpComplete);
    await fixture.whenStable();

    await expect(received).resolves.toBe('completed');
    expect(close).toHaveBeenCalledOnce();
    listener.close();
    close.mockRestore();
  });
});
