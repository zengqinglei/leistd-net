import { ChangeDetectionStrategy, Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { page, userEvent } from 'vitest/browser';

import { focusWithKeyboard } from '../../utils/keyboard-focus.testing';
import { parkPointer } from '../../utils/pointer.testing';
import { StatusBadge } from './status-badge';

import type { StatusTone } from './status-badge';

@Component({
  selector: 'app-test-status-badge-host',
  imports: [StatusBadge],
  // 上下留白：命中检测只认视口内的点，按钮要能滚到视口中间
  template: `<div class="py-40">
      <app-status-badge [label]="label()" [tone]="tone()" [reason]="reason()" />
    </div>
    <p data-testid="elsewhere">Elsewhere</p>`,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class Host {
  readonly label = signal('Failed');
  readonly tone = signal<StatusTone>('destructive');
  readonly reason = signal<string | null>('Connection refused');
}

/** 有原因时整枚徽章可聚焦、带 i 图标，悬停或聚焦显示原因，原因并进可访问名称；没有原因时是普通徽章。 */
describe('StatusBadge', () => {
  async function render(reason: string | null = 'Connection refused', label = 'Failed') {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.reason.set(reason);
    fixture.componentInstance.label.set(label);
    await fixture.whenStable();
    const root = fixture.nativeElement as HTMLElement;
    return {
      root,
      button: root.querySelector<HTMLButtonElement>('[data-testid="status-badge-reason"]'),
    };
  }

  it.each([
    ['neutral', 'secondary'],
    ['muted', 'outline'],
    ['warning', 'warning'],
    ['destructive', 'destructive'],
  ] as const)('renders the %s tone as the %s badge variant', async (tone, variant) => {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.reason.set(null);
    fixture.componentInstance.tone.set(tone);
    await fixture.whenStable();
    const badge = (fixture.nativeElement as HTMLElement).querySelector('[data-slot="badge"]')!;

    expect(badge.getAttribute('data-variant')).toBe(variant);
    expect(badge.hasAttribute('appStatusDot')).toBe(true);
  });

  const tooltip = () => document.querySelector('[role="tooltip"]');
  const elsewhere = () => document.querySelector<HTMLElement>('[data-testid="elsewhere"]')!;

  afterEach(async () => {
    await userEvent.keyboard('{Escape}');
  });

  it('renders a plain status badge without a reason', async () => {
    const { root, button } = await render(null);

    expect(button).toBeNull();
    const badge = root.querySelector('[data-slot="badge"]')!;
    expect(badge.textContent?.trim()).toBe('Failed');
    expect(badge.getAttribute('data-variant')).toBe('destructive');
    expect(badge.querySelector('ng-icon')).toBeNull();
  });

  // 原因在可访问名称里而不是 aria-describedby：Brain Tooltip 收起时会删掉宿主的 aria-describedby，
  // 三个时点（悬停前、悬停中、收起后）读屏都要读得到原因
  it('keeps the reason in the accessible name before, during and after the tooltip', async () => {
    const { button } = await render();
    const name = () => button!.textContent?.replace(/\s+/g, ' ').trim();

    expect(button!.querySelector('ng-icon[name="lucideInfo"]')).not.toBeNull();
    expect(button!.querySelector('[data-slot="badge"]')?.textContent?.trim()).toBe('Failed');
    expect(name()).toBe('Failed Connection refused');

    await userEvent.hover(button!);
    await vi.waitFor(() => expect(tooltip()).not.toBeNull());
    expect(name()).toBe('Failed Connection refused');

    await userEvent.hover(elsewhere());
    await vi.waitFor(() => expect(tooltip()).toBeNull());
    expect(name()).toBe('Failed Connection refused');
    expect(button!.getAttribute('aria-describedby')).toBeNull();
  });

  it('shows the reason on hover and hides it when the pointer leaves', async () => {
    const { button } = await render();

    await userEvent.hover(button!);
    await vi.waitFor(() => expect(tooltip()?.textContent).toContain('Connection refused'));

    await userEvent.hover(elsewhere());
    await vi.waitFor(() => expect(tooltip()).toBeNull());
  });

  it('shows the reason on keyboard focus and hides it on Escape', async () => {
    await parkPointer();
    const { button } = await render();
    expect(tooltip()).toBeNull();

    await focusWithKeyboard(button!);
    await vi.waitFor(() => expect(tooltip()?.textContent).toContain('Connection refused'));

    await userEvent.keyboard('{Escape}');
    await vi.waitFor(() => expect(tooltip()).toBeNull());
  });

  it.each(['Connection refused', null])(
    'keeps the full status on one line at 390px (%s)',
    async (reason) => {
      await page.viewport(390, 844);
      onTestFinished(() => page.viewport(1280, 800));
      const label = '[Ŕéđéçöđé þéñđîñĝ]';
      const { root } = await render(reason, label);
      const badge = root.querySelector<HTMLElement>('[data-slot="badge"]')!;
      const range = document.createRange();
      range.selectNode(badge.firstChild!);

      expect(badge.textContent?.trim()).toBe(label);
      expect(range.getClientRects()).toHaveLength(1);
      expect(range.getBoundingClientRect().right).toBeLessThan(badge.getBoundingClientRect().right);
      expect(badge.scrollWidth).toBeLessThanOrEqual(badge.clientWidth);
    },
  );
});
