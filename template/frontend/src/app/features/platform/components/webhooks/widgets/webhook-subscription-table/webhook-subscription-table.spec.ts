import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, DeferBlockState, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';

//#if (IncludeLocalization)
import { provideTranslocoTesting } from '../../../../../../core/i18n/transloco.testing';
//#endif
import { TruncatedTooltip } from '../../../../../../shared/directives/truncated-tooltip';
import { focusWithKeyboard } from '../../../../../../shared/utils/keyboard-focus.testing';
import { parkPointer } from '../../../../../../shared/utils/pointer.testing';
import { WebhookSubscriptionOutputDto } from '../../../../dtos/webhook.dto';
import { WebhookSubscriptionTable } from './webhook-subscription-table';

const LONG_NAME = 'Order fulfilment notifications for the regional warehouse integration endpoint';

function subscription(id: string, name: string): WebhookSubscriptionOutputDto {
  return {
    id,
    name,
    url: `https://example.com/${id}`,
    eventTypes: ['*'],
    headers: {},
    secretPrefix: 'whsec_ab',
    isEnabled: true,
    creationTime: '2026-11-01T00:00:00.000Z',
  };
}

/** 订阅名称截断时才提示全文：截断的名称可聚焦并给出完整名称，放得下的名称不提示、不多一个 Tab 停靠点。 */
describe('WebhookSubscriptionTable', () => {
  let fixture: ComponentFixture<WebhookSubscriptionTable>;

  const host = () => fixture.nativeElement as HTMLElement;
  const tooltip = () => document.querySelector<HTMLElement>('[role="tooltip"]');
  const nameOf = (text: string) =>
    Array.from(
      host().querySelectorAll<HTMLElement>('[data-testid="webhook-subscription-name"]'),
    ).find((span) => span.textContent?.trim() === text)!;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [WebhookSubscriptionTable],
      // prettier-ignore
      providers: [
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        //#if (IncludeLocalization)
        ...provideTranslocoTesting(['en']),
        //#endif
      ],
    }).compileComponents();

    // 聚焦与悬停打开提示：先停车，残留指针悬停出的提示会被读成这一个
    await parkPointer();
    fixture = TestBed.createComponent(WebhookSubscriptionTable);
    host().style.display = 'block';
    host().style.width = '390px';
    fixture.componentRef.setInput('subscriptions', [
      subscription('long', LONG_NAME),
      {
        ...subscription('short', 'Ops'),
        isEnabled: false,
        disabledReason: 'consecutiveFailures',
        firstFailureAt: '2026-11-06T01:00:00.000Z',
      },
    ]);
    fixture.componentRef.setInput('totalCount', 2);
    fixture.detectChanges();
    // 表格包在 @defer 里，测试环境不会自己渲染它
    const [table] = await fixture.getDeferBlocks();
    await table.render(DeferBlockState.Complete);
    fixture.autoDetectChanges();
    onTestFinished(() => document.querySelector('.cdk-overlay-container')?.remove());
    await expect.poll(() => nameOf(LONG_NAME).getAttribute('tabindex')).toBe('0');
  });

  it('puts the full name of a cut subscription into a focusable tooltip', async () => {
    const name = nameOf(LONG_NAME);
    expect(name.scrollWidth).toBeGreaterThan(name.clientWidth);

    await focusWithKeyboard(name);

    await expect.poll(() => tooltip()?.textContent?.trim() ?? '').toBe(LONG_NAME);
  });

  it('gives no tooltip and no tab stop to a name that fits', async () => {
    const name = nameOf('Ops');
    expect(name.scrollWidth).toBeLessThanOrEqual(name.clientWidth);
    expect(name.hasAttribute('tabindex')).toBe(false);

    // 断言提示指令的判定（未启用），不靠等一段时间没看到提示
    const directive = fixture.debugElement
      .queryAll(By.directive(TruncatedTooltip))
      .find((element) => element.nativeElement === name)!
      .injector.get(TruncatedTooltip);
    expect(directive.truncated()).toBe(false);
  });

  it('uses the expanded reason on the disabled badge without expanding the row', async () => {
    const row = nameOf('Ops').closest('tr')!;
    const button = row.querySelector<HTMLButtonElement>('[data-testid="status-badge-reason"]')!;
    const expander = row.querySelector<HTMLButtonElement>('button[aria-expanded]')!;
    const badge = button.querySelector<HTMLElement>('[hlmBadge]')!;
    expect(getComputedStyle(badge).whiteSpace).toBe('nowrap');
    expect(badge.scrollWidth).toBeLessThanOrEqual(badge.clientWidth);
    expect(
      nameOf(LONG_NAME).closest('tr')?.querySelector('[data-testid="status-badge-reason"]'),
    ).toBeNull();

    button.click();
    expect(expander.getAttribute('aria-expanded')).toBe('false');
    expander.click();
    await fixture.whenStable();
    const reason = document
      .getElementById(button.getAttribute('aria-describedby')!)
      ?.textContent?.trim();
    expect(reason).toBeTruthy();
    expect(
      host().querySelector('[data-testid="webhook-disabled-reason"]')?.textContent?.trim(),
    ).toBe(reason);
  });
});
