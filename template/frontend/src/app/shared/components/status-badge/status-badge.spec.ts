import { ChangeDetectionStrategy, Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { userEvent } from 'vitest/browser';

import { expectTouchTarget, setCoarsePointer } from '../../utils/coarse-pointer.testing';
import { focusWithKeyboard } from '../../utils/keyboard-focus.testing';
import { parkPointer } from '../../utils/pointer.testing';
import { StatusBadge } from './status-badge';

@Component({
  selector: 'app-test-status-badge-host',
  imports: [StatusBadge],
  // 上下留白：命中检测只认视口内的点，按钮要能滚到视口中间
  template: `<div class="py-40">
      <app-status-badge label="Failed" variant="destructive" [reason]="reason()" />
    </div>
    <p data-testid="elsewhere">Elsewhere</p>`,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class Host {
  readonly reason = signal<string | null>('Connection refused');
}

/** 有原因时整枚徽章可聚焦、带 i 图标，悬停或聚焦显示原因并经 aria-describedby 关联；没有原因时是普通徽章。 */
describe('StatusBadge', () => {
  async function render(reason: string | null = 'Connection refused') {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.reason.set(reason);
    await fixture.whenStable();
    const root = fixture.nativeElement as HTMLElement;
    return {
      root,
      button: root.querySelector<HTMLButtonElement>('[data-testid="status-badge-reason"]'),
    };
  }

  const tooltip = () => document.querySelector('[role="tooltip"]');
  const elsewhere = () => document.querySelector<HTMLElement>('[data-testid="elsewhere"]')!;

  afterEach(async () => {
    await setCoarsePointer(false);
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

  it('describes the badge with the reason for screen readers', async () => {
    const { root, button } = await render();

    expect(button!.textContent?.trim()).toBe('Failed');
    expect(button!.querySelector('ng-icon[name="lucideInfo"]')).not.toBeNull();
    const description = root.querySelector(`#${button!.getAttribute('aria-describedby')}`);
    expect(description?.textContent?.trim()).toBe('Connection refused');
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

  it('keeps a 44px hit area on coarse pointers', async () => {
    await setCoarsePointer(true);
    const { button } = await render();

    expectTouchTarget(button!);
  });
});
