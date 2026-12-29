const STORAGE_KEY = 'last-area';

/** 本浏览器上次停留在管理后台还是工作空间；没有记录时返回 `null`。 */
export function lastArea(): 'platform' | 'workspace' | null {
  const area = localStorage.getItem(STORAGE_KEY);
  return area === 'platform' || area === 'workspace' ? area : null;
}

/** 记下地址所在的区；公共页、认证页等两区之外的地址，以及两区共用的个人设置，不改动记录。 */
export function rememberArea(url: string): void {
  const area = /^(?:\/w\/[^/]+)?\/(platform|workspace(?!\/settings))(?:[/?#]|$)/.exec(url)?.[1];
  if (area) localStorage.setItem(STORAGE_KEY, area);
}
