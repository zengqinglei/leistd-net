import { FlexibleConnectedPositionStrategy, OverlayRef } from '@angular/cdk/overlay';

/** 锚定浮层与视口四边的留白（px），与 Brain Tooltip 的边距相同。 */
export const HLM_VIEWPORT_MARGIN = 8;

/**
 * 项目补充（Spartan #1959 的绕过，上游提供边距与推入输入后移除）：锚定浮层四边都留出视口边距。
 *
 * 先用 CDK 的公开选项：视口边距、关掉弹性尺寸（它把长内容塞进锚点到视口边的空隙，不认边距）、放不下时推入。
 * 这些仍会贴边：CDK 判断放得下时起始侧（左、上）只比到 0；推入不计 Brain 随后经 transform 加上的侧向偏移。
 * 所以每次定位后按面板最终渲染的矩形再修正一次，修正量写在独立的 CSS `translate` 上，重算前先清掉，
 * CDK 的锚点选择与 Brain 的偏移照常生效。
 *
 * @param locked 锁定位置：首次定位或视口尺寸变化时重新定位并修正，
 *   滚动时沿用修正量，让面板随锚点滚出视口。面板尺寸变化后越出边距（内容异步读回、候选变多）时，
 *   重新选一次方向；仍在边距内则不动，避免筛选时来回跳。已随锚点滚出边距的面板不重选，否则会离开锚点跳回视口。
 */
export function fitInsideViewport(
  strategy: FlexibleConnectedPositionStrategy,
  locked = false,
): FlexibleConnectedPositionStrategy {
  let pane: HTMLElement | undefined;
  let correctedAt: { width: number; height: number } | undefined;
  let scrolledOut = false;
  const resized = new ResizeObserver(() => {
    if (scrolledOut) return;
    const shift = pane && shiftInside(pane);
    if (!shift?.dx && !shift?.dy) return;
    correctedAt = undefined;
    strategy.apply();
  });
  const attach = strategy.attach.bind(strategy);
  strategy.attach = (overlayRef: OverlayRef) => {
    pane = overlayRef.overlayElement;
    correctedAt = undefined;
    attach(overlayRef);
    if (locked) resized.observe(pane);
  };
  const detach = strategy.detach.bind(strategy);
  strategy.detach = () => {
    resized.disconnect();
    detach();
  };
  const apply = strategy.apply.bind(strategy);
  strategy.apply = () => {
    if (!pane) return apply();
    const viewport = pane.ownerDocument.documentElement;
    if (
      correctedAt &&
      correctedAt.width === viewport.clientWidth &&
      correctedAt.height === viewport.clientHeight
    ) {
      apply();
      const shift = shiftInside(pane);
      scrolledOut = !!shift?.dx || !!shift?.dy;
      return;
    }
    scrolledOut = false;
    pane.style.translate = '';
    // CDK 锁定后只沿用上次的方向与推入量，临时解锁才会重选
    strategy.withLockedPosition(false);
    apply();
    strategy.withLockedPosition(locked);
    const shift = shiftInside(pane);
    if (shift?.dx || shift?.dy) pane.style.translate = `${shift.dx}px ${shift.dy}px`;
    correctedAt =
      shift && locked
        ? { width: viewport.clientWidth, height: viewport.clientHeight }
        : undefined;
  };
  return strategy
    .withViewportMargin(HLM_VIEWPORT_MARGIN)
    .withFlexibleDimensions(false)
    .withPush(true);
}

/** 面板移回视口边距以内所需的平移；比可用宽（高）度还大时贴起始侧边距。面板还没有尺寸时返回 undefined。 */
function shiftInside(pane: HTMLElement): { dx: number; dy: number } | undefined {
  const rect = pane.getBoundingClientRect();
  if (!rect.width && !rect.height) return undefined;
  const { clientWidth, clientHeight } = pane.ownerDocument.documentElement;
  const shift = (start: number, end: number, size: number) =>
    start < HLM_VIEWPORT_MARGIN || end - start > size - 2 * HLM_VIEWPORT_MARGIN
      ? HLM_VIEWPORT_MARGIN - start
      : end > size - HLM_VIEWPORT_MARGIN
        ? size - HLM_VIEWPORT_MARGIN - end
        : 0;
  return {
    dx: shift(rect.left, rect.right, clientWidth),
    dy: shift(rect.top, rect.bottom, clientHeight),
  };
}
