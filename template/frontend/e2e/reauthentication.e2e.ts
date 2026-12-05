import { randomBytes } from 'node:crypto';

import { type APIRequestContext, expect, request, test } from '@playwright/test';

import { admin, signIn } from './support/accounts';
import { json } from './support/http';
import { freshTotp, totp } from './support/totp';

// 改邮箱这类本人账户安全操作要求会话近期完成过多因素认证。判定只看会话本身，请求体不带任何证明：
// 记住设备而跳过第二步的登录是单因素会话，改邮箱时当场确认身份（二次验证），通过后会话就地升为多因素、
// 原请求原样重发；有效期内的下一次不再询问。
// 不等真实时间、也不改服务端时间：记住设备的登录天然就是需要确认身份的会话。
test(
  'confirms identity before changing the email on a remembered device, then stops asking',
  { tag: ['@auth', '@proves:auth-session'] },
  async ({ page, baseURL }) => {
    const suffix = randomBytes(4).toString('hex');
    const username = `reauth_${suffix}`;
    const password = `Rea!${randomBytes(12).toString('hex')}Aa1`;
    const account = { key: 'admin' as const, username, password };

    const host = await request.newContext({ baseURL });
    try {
      await signIn(host, admin());
      await json(
        await host.post('/api/v1/users', {
          data: { username, email: `${username}@example.com`, password, isEmailVerified: true },
        }),
      );
    } finally {
      await host.dispose();
    }

    // page.request 与页面共用 Cookie：会话与记住设备的 Cookie 都留给页面
    await signIn(page.request, account);
    const setup = await json<{ setupId: string; secret: string }>(
      await page.request.post('/api/v1/auth/me/two-factor/setup', { data: {} }),
    );
    // 同一步的验证码只认一次。服务端容许前后各一步的时钟漂移：启用用上一步、登录第二步用这一步、
    // 确认身份用下一步，三次各不相同，不必等下一个 30 秒
    await freshTotp(setup.secret);
    const now = Date.now();
    const code = (step: -1 | 0 | 1) => totp(setup.secret, now + step * 30_000);
    await json(
      await page.request.post('/api/v1/auth/me/two-factor/enable', {
        data: { setupId: setup.setupId, code: code(-1) },
      }),
    );

    // 用身份验证器完成第二步并记住此设备，再以口令登录：记住的设备跳过第二步，会话只有一个因素
    await signOut(page.request);
    const first = await json<{ requiresTwoFactor: boolean }>(
      await page.request.post('/api/v1/auth/session-login', {
        data: { usernameOrEmail: username, password },
      }),
    );
    expect(first.requiresTwoFactor).toBe(true);
    await json(
      await page.request.post('/api/v1/auth/two-factor', {
        data: { code: code(0), rememberDevice: true },
      }),
    );
    await signOut(page.request);
    await signIn(page.request, account);

    const changed = `changed-${suffix}@example.com`;
    await page.goto('/workspace/settings/profile');
    await page.locator('#profile-email').fill(changed);
    await page.locator('app-profile-panel form button[type="submit"]').click();

    // 有第二因子的账号走二次验证，不再收口令；验证码填满即提交
    const dialog = page.getByTestId('reauthenticate-form');
    await expect(dialog).toHaveAttribute('data-method', 'authenticator');
    await dialog.locator('#reauthenticate-code').fill(code(1));

    // 验证通过后重发原来那次保存：对话框关闭、仍在原页面，邮箱已写入
    await expect(dialog).toHaveCount(0);
    await expect(page).toHaveURL(/\/workspace\/settings\/profile$/);
    await expect.poll(async () => (await me(page.request)).email).toBe(changed);

    // 会话已升为多因素、认证时刻是刚才：有效期内再改不再询问
    const again = `again-${suffix}@example.com`;
    await page.locator('#profile-email').fill(again);
    // 上一次保存的成功提示正盖在"保存"按钮上：在输入框里回车提交同一个表单
    await page.locator('#profile-email').press('Enter');
    await expect.poll(async () => (await me(page.request)).email).toBe(again);
    await expect(dialog).toHaveCount(0);
  },
);

async function signOut(context: APIRequestContext): Promise<void> {
  await json(await context.post('/api/v1/auth/logout', { data: {} }));
}

async function me(context: APIRequestContext): Promise<{ email: string }> {
  return json<{ email: string }>(await context.get('/api/v1/auth/me'));
}
