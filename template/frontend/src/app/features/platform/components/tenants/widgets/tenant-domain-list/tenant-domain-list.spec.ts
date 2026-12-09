import { Component, provideZonelessChangeDetection, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FormField, form } from '@angular/forms/signals';
import { provideErrorStateMatcher } from '@spartan-ng/brain/forms';

//#if (IncludeLocalization)
import { provideTranslocoTesting } from '../../../../../../core/i18n/transloco.testing';
//#endif
import { renderSubmission } from '../../../../../../core/validation/form-submission.testing';
import { SubmitErrorStateMatcher } from '../../../../../../core/validation/submit-error-state-matcher';
import { normalizeTenantDomain } from '../../../../dtos/tenant.dto';
import { TenantDomainList } from './tenant-domain-list';

@Component({
  imports: [TenantDomainList, FormField],
  template: `
    <app-tenant-domain-list
      inputId="domain"
      label="Domains"
      hint="Shared by tenants"
      addLabel="Add"
      removeLabel="Remove"
      invalidText="Invalid domain"
      [formField]="domainForm.domains"
    />
  `,
})
class HostComponent {
  readonly model = signal({ domains: ['acme.example'] });
  readonly domainForm = form(this.model);
}

describe('TenantDomainList', () => {
  let fixture: ComponentFixture<HostComponent>;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      imports: [HostComponent],
      providers: [
        provideZonelessChangeDetection(),
        provideErrorStateMatcher(SubmitErrorStateMatcher),
        //#if (IncludeLocalization)
        ...provideTranslocoTesting(['en']),
        //#endif
      ],
    });
    fixture = TestBed.createComponent(HostComponent);
    await fixture.whenStable();
  });

  afterEach(() => fixture.destroy());

  const host = () => fixture.nativeElement as HTMLElement;
  const input = () => host().querySelector<HTMLInputElement>('#domain')!;
  const items = () => Array.from(host().querySelectorAll('li')).map((li) => li.textContent!.trim());
  const shownErrors = () =>
    Array.from(host().querySelectorAll('hlm-field-error'))
      .map((element) => element.textContent!.trim())
      .filter((text) => text.length > 0);

  async function type(value: string): Promise<void> {
    input().value = value;
    input().dispatchEvent(new Event('input'));
    await fixture.whenStable();
  }

  async function pressEnter(): Promise<void> {
    await renderSubmission(fixture, () =>
      input().dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true })),
    );
  }

  it('adds a normalized domain on Enter and clears the input', async () => {
    await type('  Corp.Example.  ');
    await pressEnter();

    expect(items()).toEqual(['acme.example', 'corp.example']);
    expect(fixture.componentInstance.model().domains).toEqual(['acme.example', 'corp.example']);
    expect(input().value).toBe('');
  });

  it('adds with the Add button and ignores a domain that is already listed', async () => {
    await type('ACME.example');
    await renderSubmission(fixture, () =>
      host().querySelector<HTMLButtonElement>('button[hlmBtn]')!.click(),
    );

    expect(items()).toEqual(['acme.example']);
    expect(input().value).toBe('');
  });

  it.each([
    'portal.example:8443',
    'portal.example/login',
    '*.example',
    '192.168.1.10',
    'localhost',
  ])('keeps %j out of the list and explains the format', async (value) => {
    await type(value);
    await pressEnter();

    expect(items()).toEqual(['acme.example']);
    expect(shownErrors()).toEqual(['Invalid domain']);
    expect(input().getAttribute('aria-invalid')).toBe('true');
    expect(document.activeElement).toBe(input());
    // 说明与错误二选一
    expect(host().querySelector('[data-slot="field-description"]')).toBeNull();
  });

  it('removes a domain with its badge button', async () => {
    host()
      .querySelector<HTMLButtonElement>('li button[aria-label="Remove: acme.example"]')!
      .click();
    await fixture.whenStable();

    expect(items()).toEqual([]);
    expect(fixture.componentInstance.model().domains).toEqual([]);
    expect(fixture.componentInstance.domainForm.domains().dirty()).toBe(true);
  });

  it('normalizes like the server: trailing dot, case and internationalized names', () => {
    expect(normalizeTenantDomain(' Portal.Example.COM. ')).toBe('portal.example.com');
    expect(normalizeTenantDomain('例子.测试')).toBe('xn--fsqu00a.xn--0zwm56d');
    expect(normalizeTenantDomain('-bad.example')).toBeNull();
    expect(normalizeTenantDomain(`${'a'.repeat(64)}.example`)).toBeNull();
    expect(normalizeTenantDomain('例子.测试:8080')).toBeNull();
    // 转码前就拒绝：否则路径、查询、邮箱本地部分会被 URL 静默丢掉
    expect(normalizeTenantDomain('例子.测试/')).toBeNull();
    expect(normalizeTenantDomain('例子.测试?x=1')).toBeNull();
    expect(normalizeTenantDomain('alice@例子.测试')).toBeNull();
  });
});
