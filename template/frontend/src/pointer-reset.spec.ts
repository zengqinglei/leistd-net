// 本条不移动指针：铺满视口的元素若被悬停，只能是前面的 spec 文件留下的（单独运行本文件时没有前一个文件，恒通过）。
it('starts each spec file with the mouse outside the page content', async () => {
  const cover = document.createElement('div');
  cover.style.cssText = 'position: fixed; inset: 0';
  document.body.append(cover);
  onTestFinished(() => cover.remove());

  // 元素出现在静止的指针下时，浏览器稍后才补算悬停
  await new Promise((resolve) => setTimeout(resolve, 300));
  expect(cover.matches(':hover')).toBe(false);
});
