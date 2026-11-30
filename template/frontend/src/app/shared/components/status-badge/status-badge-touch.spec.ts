import { ChangeDetectionStrategy, Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';

import { expectTouchTarget, setCoarsePointer, tapAt } from '../../utils/coarse-pointer.testing';
import { StatusBadge } from './status-badge';

@Component({
  selector: 'app-test-touch-status-badge-host',
  imports: [StatusBadge],
  template: `<div class="py-40">
      <app-status-badge label="Failed" variant="destructive" reason="Connection refused" />
    </div>
    <button type="button">Elsewhere</button>`,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class Host {}

describe('StatusBadge on a touch screen', () => {
  afterEach(async () => {
    await setCoarsePointer(false);
  });

  it('opens beside the badge and closes on another tap or an outside tap', async () => {
    await setCoarsePointer(true);
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    const root = fixture.nativeElement as HTMLElement;
    const trigger = root.querySelector<HTMLButtonElement>('[data-testid="status-badge-reason"]')!;
    const outside = root.querySelector<HTMLButtonElement>(':scope > button')!;
    const panel = () => document.querySelector<HTMLElement>('[data-slot="popover-content"]');
    const openDetails = vi.fn();
    root.addEventListener('click', openDetails);

    expectTouchTarget(trigger);
    const tapBadge = () => tapAt(trigger, 0, 0);
    await tapBadge();
    await expect.poll(() => panel()?.textContent?.trim()).toBe('Connection refused');
    const anchor = trigger.getBoundingClientRect();
    const popover = panel()!.getBoundingClientRect();
    expect(Math.abs(popover.left - anchor.left)).toBeLessThan(12);
    expect(popover.top - anchor.bottom).toBeLessThan(12);
    expect(popover.top).toBeGreaterThanOrEqual(anchor.bottom);
    expect(trigger.getAttribute('aria-expanded')).toBe('true');
    expect(
      document.getElementById(trigger.getAttribute('aria-describedby')!)?.textContent?.trim(),
    ).toBe('Connection refused');

    await tapBadge();
    await expect.poll(panel).toBeNull();
    await tapBadge();
    await expect.poll(panel).not.toBeNull();
    expect(openDetails).not.toHaveBeenCalled();
    await tapAt(outside, 0, 0);
    await expect.poll(panel).toBeNull();
  });
});
