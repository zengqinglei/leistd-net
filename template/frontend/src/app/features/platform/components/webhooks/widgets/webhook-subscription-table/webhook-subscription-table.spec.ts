import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, DeferBlockState, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';
import { page, userEvent } from 'vitest/browser';

//#if (IncludeLocalization)
import { provideTranslocoTesting } from '../../../../../../core/i18n/transloco.testing';
//#endif
import { TruncatedTooltip } from '../../../../../../shared/directives/truncated-tooltip';
import { focusWithKeyboard } from '../../../../../../shared/utils/keyboard-focus.testing';
import { parkPointer } from '../../../../../../shared/utils/pointer.testing';
import { readRowMenu } from '../../../../../../shared/utils/row-menu.testing';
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
    const reason = button.querySelector('.sr-only')?.textContent?.trim();
    expect(reason).toBeTruthy();
    expect(
      host().querySelector('[data-testid="webhook-disabled-reason"]')?.textContent?.trim(),
    ).toBe(reason);
  });

  // 事件列只装徽章，不能比主列还宽；地址先露出域名，完整地址在展开详情里
  it('gives the name column the most room and starts the address at its host', async () => {
    await page.viewport(1440, 900);
    onTestFinished(() => page.viewport(1280, 800));
    host().style.width = '1126px';
    const fit = () =>
      host().querySelector('[data-table-fit]')?.getAttribute('data-table-fit') ?? null;
    await expect.poll(fit).toBe('desktop');
    const [name, ...others] = [...host().querySelectorAll<HTMLElement>('thead th')].map(
      (head) => head.getBoundingClientRect().width,
    );
    expect(others).toHaveLength(5);
    expect(name).toBeGreaterThan(Math.max(...others));

    const row = host().querySelector<HTMLElement>('tbody tr')!;
    expect(row.textContent).toContain('example.com/long');
    expect(row.textContent).not.toContain('https://');
    row.querySelector<HTMLButtonElement>('button[aria-expanded]')!.click();
    await fixture.whenStable();
    expect(
      host().querySelector('[data-testid="webhook-subscription-detail"]')!.textContent,
    ).toContain('https://example.com/long');
  });

  // 列里只放得下第一个事件：数量完整可见，点开列出全部
  it('lists every event of a subscription behind its summary', async () => {
    const eventTypes = [
      'warehouse.regional.shipment.delivery.confirmed',
      'order.created',
      'order.cancelled',
    ];
    fixture.componentRef.setInput('subscriptions', [
      { ...subscription('events', 'Ops'), eventTypes },
    ]);
    await page.viewport(1440, 900);
    onTestFinished(() => page.viewport(1280, 800));
    host().style.width = '710px';
    const summary = () =>
      host().querySelector<HTMLElement>('tbody [data-testid="webhook-events-summary"]');
    await expect.poll(summary).not.toBeNull();

    const cell = summary()!.closest('td')!.getBoundingClientRect();
    const count = summary()!.lastElementChild!;
    expect(count.textContent).toContain('+2');
    expect(count.getBoundingClientRect().right).toBeLessThanOrEqual(cell.right);

    await userEvent.click(summary()!.closest('button')!);
    const labels = () =>
      [...document.querySelectorAll('[data-testid="readonly-list"] li')].map((item) =>
        item.textContent?.trim(),
      );
    await expect.poll(labels).toEqual(eventTypes);
  });

  it('fits all three row actions inside the actions column', async () => {
    fixture.componentRef.setInput('canManage', true);
    host().style.width = '1200px';
    await page.viewport(1280, 800);
    await fixture.whenStable();

    const cell = host().querySelector<HTMLElement>('td[data-column-type="actions"]')!;
    const buttons = [...cell.querySelectorAll('button')].filter((button) =>
      button.checkVisibility(),
    );
    expect(buttons).toHaveLength(3);
    const { left, right } = cell.getBoundingClientRect();
    for (const button of buttons) {
      const box = button.getBoundingClientRect();
      expect(box.left).toBeGreaterThanOrEqual(left);
      expect(box.right).toBeLessThanOrEqual(right);
    }
  });

  // 轮换使旧签名密钥失效、停用让待投递记录失败、删除不可恢复：都在「…」分隔线之后；启用留在之前
  it('puts secret rotation, disabling and deletion after a separator', async () => {
    fixture.componentRef.setInput('canManage', true);
    await page.viewport(1280, 800);
    onTestFinished(() => page.viewport(1280, 800));
    await fixture.whenStable();
    const trigger = (index: number) =>
      host().querySelectorAll<HTMLElement>('tbody [data-row-action="menu"]')[index];
    const settle = () => fixture.whenStable();

    expect(await readRowMenu(trigger(0), settle)).toEqual([
      'view-deliveries',
      '|',
      '!rotate-secret',
      '!disable',
      '!delete',
    ]);
    expect(await readRowMenu(trigger(1), settle)).toEqual([
      'view-deliveries',
      'enable',
      '|',
      '!rotate-secret',
      '!delete',
    ]);
  });

  // 只读：sm 起平铺查看投递；<sm 与可管理行一样收进「…」，菜单只有这一项
  it('folds the read-only view-deliveries action into the menu on narrow screens', async () => {
    await page.viewport(390, 844);
    onTestFinished(() => page.viewport(1280, 800));
    await fixture.whenStable();
    const actions = () =>
      [...host().querySelectorAll<HTMLElement>('tbody tr:first-child [data-row-action]')].map(
        (button) => button.dataset['rowAction'],
      );
    await expect.poll(actions).toEqual(['menu']);
    const trigger = host().querySelector<HTMLElement>('tbody [data-row-action="menu"]')!;
    expect(await readRowMenu(trigger, () => fixture.whenStable())).toEqual(['view-deliveries']);

    await page.viewport(1280, 800);
    await expect.poll(actions).toEqual(['view-deliveries']);
  });
});
