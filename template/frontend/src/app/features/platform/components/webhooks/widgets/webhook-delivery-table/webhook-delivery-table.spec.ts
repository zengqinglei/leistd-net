import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, DeferBlockState, TestBed } from '@angular/core/testing';
//#if (IncludeLocalization)
import { TranslocoService } from '@jsverse/transloco';
//#endif
import { page } from 'vitest/browser';

//#if (IncludeLocalization)
import enWebhooks from '../../../../../../../../public/i18n/webhooks/en.json';
import { provideTranslocoTesting } from '../../../../../../core/i18n/transloco.testing';
//#endif
import { WebhookDeliveryOutputDto } from '../../../../dtos/webhook.dto';
import { WebhookDeliveryTable } from './webhook-delivery-table';

function delivery(
  id: string,
  status: WebhookDeliveryOutputDto['status'],
): WebhookDeliveryOutputDto {
  return {
    id,
    eventId: `evt-${id}`,
    eventType: 'order.created',
    subscriptionId: 'sub-1',
    subscriptionName: 'ERP order sync',
    subscriptionUrl: 'https://erp.example.com/hooks',
    status,
    attemptCount: 1,
    lastStatusCode: status === 'succeeded' ? 200 : 503,
    nextAttemptAt: status === 'pending' ? '2026-11-07T10:05:00.000Z' : null,
    nextTrigger: status === 'pending' ? 'automatic' : null,
    creationTime: '2026-11-07T09:00:00.000Z',
  };
}

describe('WebhookDeliveryTable', () => {
  let fixture: ComponentFixture<WebhookDeliveryTable>;
  let table: WebhookDeliveryTable;

  const host = () => fixture.nativeElement as HTMLElement;
  const row = (id: string) =>
    host().querySelector<HTMLElement>(
      `[data-testid="webhook-delivery-row"][data-delivery-id="${id}"]`,
    )!;

  async function render(
    width: number,
    canManage = true,
    rows = [delivery('failed-1', 'failed'), delivery('pending-1', 'pending')],
  ): Promise<void> {
    await page.viewport(width, 844);
    onTestFinished(() => page.viewport(1280, 800));
    fixture = TestBed.createComponent(WebhookDeliveryTable);
    table = fixture.componentInstance;
    fixture.componentRef.setInput('deliveries', rows);
    fixture.componentRef.setInput('totalCount', rows.length);
    fixture.componentRef.setInput('canManage', canManage);
    fixture.detectChanges();
    // 表格包在 @defer 里，测试环境不会自己渲染它
    const [block] = await fixture.getDeferBlocks();
    await block.render(DeferBlockState.Complete);
    fixture.autoDetectChanges();
    await fixture.whenStable();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [WebhookDeliveryTable],
      // prettier-ignore
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        //#if (IncludeLocalization)
        ...provideTranslocoTesting(['en']),
        //#endif
      ],
    }).compileComponents();
  });

  afterEach(() => {
    fixture?.destroy();
    document.querySelector('.cdk-overlay-container')?.remove();
  });

  it('opens the details from the event type, not from the rest of the row', async () => {
    await render(1280);
    const open = vi.fn();
    table.open.subscribe(open);

    row('failed-1').click();
    expect(open).not.toHaveBeenCalled();
    const link = row('failed-1').querySelector<HTMLElement>(
      '[data-testid="webhook-delivery-open"]',
    )!;
    link.click();
    expect(open).toHaveBeenCalledWith('failed-1');
    // 关闭详情后回焦到同一个入口
    expect(table.focusDetails('failed-1')).toBe(true);
    expect(document.activeElement).toBe(link);
  });

  it('resends a finished delivery and explains why a retrying one cannot be resent', async () => {
    await render(1280);
    const retry = vi.fn();
    table.retry.subscribe(retry);
    const resend = (id: string) =>
      row(id).querySelector<HTMLButtonElement>('[data-row-action="retry"]')!;

    resend('failed-1').click();
    expect(retry).toHaveBeenCalledWith(expect.objectContaining({ id: 'failed-1' }));
    expect(resend('pending-1').disabled).toBe(true);
    expect(resend('pending-1').getAttribute('aria-label')).toMatch(/still retrying|retryPending/i);
  });

  it('drops the action column without the manage permission', async () => {
    await render(1280, false);
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('th[data-column-type="actions"]')).toBeNull();
    expect(row('failed-1').querySelector('[data-testid="webhook-delivery-open"]')).not.toBeNull();
  });

  it('keeps the status code column and explains a failed response without an error summary', async () => {
    //#if (IncludeLocalization)
    TestBed.inject(TranslocoService).setTranslation({ webhooks: enWebhooks }, 'en');
    //#endif
    await render(1440);
    const button = row('failed-1').querySelector('[data-testid="status-badge-reason"]')!;
    expect(button.textContent).toContain('The endpoint returned HTTP 503');
    expect(row('failed-1').querySelector('td .font-mono.tabular-nums')?.textContent?.trim()).toBe(
      '503',
    );
  });

  it('uses the failed delivery error and leaves the row details closed at 390px', async () => {
    await render(390, true, [
      { ...delivery('failed-1', 'failed'), lastError: 'Connection refused' },
      { ...delivery('pending-1', 'pending'), lastError: 'Connection refused' },
    ]);
    const open = vi.fn();
    table.open.subscribe(open);
    const button = row('failed-1').querySelector<HTMLButtonElement>(
      '[data-testid="status-badge-reason"]',
    )!;
    expect(button.querySelector('.sr-only')?.textContent?.trim()).toBe('Connection refused');
    expect(row('pending-1').querySelector('[data-testid="status-badge-reason"]')).toBeNull();
    const badge = button.querySelector<HTMLElement>('[hlmBadge]')!;
    expect(getComputedStyle(badge).whiteSpace).toBe('nowrap');
    expect(badge.scrollWidth).toBeLessThanOrEqual(badge.clientWidth);
    button.click();
    expect(open).not.toHaveBeenCalled();
  });
});
