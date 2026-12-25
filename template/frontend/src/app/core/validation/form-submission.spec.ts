import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { form, FormField } from '@angular/forms/signals';
//#if (IncludeLocalization)
import { TranslocoDirective } from '@jsverse/transloco';
//#endif
import { userEvent } from 'vitest/browser';

//#if (IncludeLocalization)
import { provideTranslocoTesting } from '../i18n/transloco.testing';
//#else
import { englishText } from '../../shared/utils/english-text';
//#endif
import { injectFormSubmission } from './form-submission';

@Component({
  selector: 'app-number-field-test',
  // prettier-ignore
  imports: [
    FormField,
    //#if (IncludeLocalization)
    TranslocoDirective,
    //#endif
  ],
  //#if (IncludeLocalization)
  template: `
    <ng-container *transloco="let t">
      <input type="number" aria-label="Amount" [formField]="fields.amount" />
      @for (error of fields.amount().errors(); track error.kind) {
        <p role="alert">{{ error.message ?? t('validation.' + error.kind, error) }}</p>
      }
    </ng-container>
  `,
  //#else
  template: `
    <input type="number" aria-label="Amount" [formField]="fields.amount" />
    @for (error of fields.amount().errors(); track error.kind) {
      <p role="alert">{{ error.message ?? t('validation.' + error.kind, error) }}</p>
    }
  `,
  //#endif
})
class NumberFieldTest {
  readonly submitForm = injectFormSubmission();
  readonly fields = form(signal<{ amount: number | null }>({ amount: null }));
  //#if (!IncludeLocalization)
  protected readonly t = englishText({});
  //#endif
}

describe('native number input errors', () => {
  // 解析错误带着 FormField 指令实例（内含循环引用），整个错误对象又要当翻译参数
  it('translates the parse error of an incomplete number', async () => {
    //#if (IncludeLocalization)
    TestBed.configureTestingModule({ providers: [...provideTranslocoTesting()] });
    //#endif
    const fixture = TestBed.createComponent(NumberFieldTest);
    fixture.autoDetectChanges();
    await fixture.whenStable();
    const host = fixture.nativeElement as HTMLElement;

    await userEvent.type(host.querySelector('input')!, '-');
    await fixture.whenStable();

    expect(fixture.componentInstance.fields.amount().errors()[0].kind).toBe('parse');
    //#if (IncludeLocalization)
    expect(host.querySelector('[role="alert"]')?.textContent).toBe('validation.parse');
    //#else
    expect(host.querySelector('[role="alert"]')?.textContent).toBe('Enter a valid number.');
    //#endif
  });
});
