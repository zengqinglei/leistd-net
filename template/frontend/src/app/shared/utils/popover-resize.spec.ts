import { ChangeDetectionStrategy, Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { HlmPopoverImports } from '@spartan-ng/helm/popover';
import { page, userEvent } from 'vitest/browser';

@Component({
  imports: [HlmPopoverImports],
  template: `
    <hlm-popover sideOffset="4">
      <button
        hlmPopoverTrigger
        type="button"
        class="h-8 w-10"
        [style.position]="scrollable() ? 'absolute' : 'fixed'"
        [style.top.px]="top()"
        [style.left.px]="left()"
        [style.right.px]="right()"
        data-testid="trigger"
      >
        Open
      </button>
      <hlm-popover-content *hlmPopoverPortal="let ctx">
        <div data-testid="content" [style.height.px]="height()"></div>
      </hlm-popover-content>
    </hlm-popover>
    @if (scrollable()) {
      <div class="h-500"></div>
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class HostComponent {
  readonly top = signal(0);
  readonly left = signal<number | undefined>(40);
  readonly right = signal<number | undefined>(undefined);
  readonly scrollable = signal(false);
  readonly height = signal(40);
}

/** 打开时先显示骨架屏、数据读回后变高，或打开后视口尺寸变化的浮层。 */
describe('Popover whose content or viewport changes after opening', () => {
  beforeEach(async () => {
    await page.viewport(400, 600);
    onTestFinished(() => page.viewport(1280, 800));
  });

  const pane = () =>
    document.querySelector('[data-testid="content"]')?.closest('.cdk-overlay-pane');

  async function open(top: number, setup?: (host: HostComponent) => void) {
    const fixture = TestBed.createComponent(HostComponent);
    fixture.componentInstance.top.set(top);
    setup?.(fixture.componentInstance);
    await fixture.whenStable();
    const trigger = (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>(
      '[data-testid="trigger"]',
    )!;
    await userEvent.click(trigger);
    await expect.poll(() => pane()?.getBoundingClientRect().height).toBeGreaterThan(40);
    const grow = async (height: number) => {
      fixture.componentInstance.height.set(height);
      await fixture.whenStable();
      // 尺寸变化在下一帧布局后通知，再过一帧读到的是重新定位后的位置
      await new Promise((resolve) => requestAnimationFrame(() => requestAnimationFrame(resolve)));
      return pane()!.getBoundingClientRect();
    };
    return {
      trigger,
      button: trigger.getBoundingClientRect(),
      before: pane()!.getBoundingClientRect(),
      grow,
    };
  }

  it('flips above the trigger when it no longer fits below', async () => {
    const { button, before, grow } = await open(450);
    expect(before.top).toBeGreaterThanOrEqual(button.bottom);

    const after = await grow(240);

    expect(after.height).toBeGreaterThan(240);
    expect(after.bottom).toBeLessThanOrEqual(button.top);
    expect(after.top).toBeGreaterThanOrEqual(8);
  });

  it('stays where it is while it still fits', async () => {
    const { before, grow } = await open(100);

    const after = await grow(240);

    expect(after.height).toBeGreaterThan(240);
    expect(after.top).toBe(before.top);
    expect(after.left).toBe(before.left);
  });

  // 筛选时候选忽多忽少，面板不能在触发器上下来回跳
  it('stays above the trigger when the content shrinks again', async () => {
    const { button, grow } = await open(450);
    await grow(240);

    const after = await grow(40);

    expect(after.height).toBeLessThan(120);
    expect(after.bottom).toBeLessThanOrEqual(button.top);
  });

  it('still follows the trigger out of the viewport after it was repositioned', async () => {
    const { grow } = await open(450, (host) => host.scrollable.set(true));
    onTestFinished(() => window.scrollTo(0, 0));
    const after = await grow(240);

    window.scrollTo(0, 400);

    await expect.poll(() => pane()!.getBoundingClientRect().top).toBeCloseTo(after.top - 400, 0);
  });

  // 尺寸通知可能在滚动之后才到；触发器已滚走，面板不能单独被拉回视口
  it('stays with a trigger that has scrolled away when the content changes size', async () => {
    const { before, grow } = await open(100, (host) => host.scrollable.set(true));
    onTestFinished(() => window.scrollTo(0, 0));
    window.scrollTo(0, 400);
    await expect.poll(() => pane()!.getBoundingClientRect().top).toBeCloseTo(before.top - 400, 0);

    expect((await grow(60)).top).toBeCloseTo(before.top - 400, 0);
  });

  it('starts at the top margin and stays put when it is taller than the viewport', async () => {
    const { grow } = await open(300);

    expect((await grow(700)).top).toBe(8);
    expect((await grow(720)).top).toBe(8);
  });

  // 窄视口下为留边距平移过的面板，视口变宽后不再需要这段平移
  it('centres on the trigger again when the viewport widens', async () => {
    const { trigger, before } = await open(100, (host) => {
      host.left.set(undefined);
      host.right.set(232);
    });
    expect(before.left).toBe(8);

    await page.viewport(800, 600);

    const centre = (rect: DOMRect) => rect.left + rect.width / 2;
    await expect
      .poll(() => centre(pane()!.getBoundingClientRect()))
      .toBeCloseTo(centre(trigger.getBoundingClientRect()), 0);
  });

  it('moves back towards the trigger when a wider viewport needs less shifting', async () => {
    const { before } = await open(100, (host) => host.left.set(280));
    // 居中时右边会到 444px，打开时已被往左推
    expect(before.right).toBeLessThan(400);

    await page.viewport(440, 600);

    await expect.poll(() => pane()!.getBoundingClientRect().right).toBe(before.right + 40);
  });
});
