//#if (LocalIdentity)
import {
  PASSWORD_MAX_LENGTH,
  PASSWORD_MIN_LENGTH,
} from '../../src/app/core/validation/password-rule';
import { MockException } from '../core/models';

/** 后端常见密码表的少量样本，供 Mock 演示被拒绝的效果。 */
const COMMON_PASSWORDS = [
  '12345678',
  '123456789012',
  'password',
  'password1!',
  'p@ssw0rd',
  'qwertyuiop',
  '#1hottie',
];

/**
 * 复刻后端设置口令的入参校验（长度与常见密码），以字段错误返回，先于验证码与业务规则执行。
 * 长度区间复用前端唯一定义。
 */
export function ensureAcceptablePassword(password: unknown, field: string): void {
  const detail = describePassword(typeof password === 'string' ? password : '');
  if (detail) {
    throw new MockException(400, { errors: [{ field, detail }] });
  }
}

function describePassword(password: string): string | undefined {
  if (!password.trim()) {
    return 'Password is required.';
  }
  if (password.length < PASSWORD_MIN_LENGTH || password.length > PASSWORD_MAX_LENGTH) {
    return `Password must be between ${PASSWORD_MIN_LENGTH} and ${PASSWORD_MAX_LENGTH} characters.`;
  }
  if (COMMON_PASSWORDS.includes(password.toLowerCase())) {
    return 'This password is too common. Choose another one.';
  }
  return undefined;
}
//#endif
