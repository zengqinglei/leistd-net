import { ComponentFixture, TestBed } from '@angular/core/testing';

//#if (IncludeLocalization)
import { provideTranslocoTesting } from '../../../../../../core/i18n/transloco.testing';
//#endif
import { AccountPreferencesService } from '../../../../../../core/services/account-preferences-service';
import { OpenApplicationOutputDto } from '../../../../dtos/open-application.dto';
import { OpenApplicationDetailSheet } from './open-application-detail-sheet';

const APPLICATION: OpenApplicationOutputDto = {
  id: 'portal-id',
  clientId: 'portal',
  displayName: 'Customer portal',
  homeUrl: 'https://portal.example.test/',
  showInSwitcher: true,
  applicationType: 'web',
  clientType: 'confidential',
  redirectUris: ['https://portal.example.test/signin'],
  postLogoutRedirectUris: ['https://portal.example.test/signout'],
  permissions: ['ept:token', 'gt:authorization_code'],
  requirements: ['ft:pkce'],
  settings: {},
  properties: {},
  hasClientSecret: true,
  sessionBound: null,
  creationTime: '2026-05-01T09:00:00Z',
};

/** 断言用的文案：多语言形态下单测词条为空、回落成键名；不含本地化时是组件内的英文表。 */
const TEXT = {
  //#if (IncludeLocalization)
  notSet: 'openApp.detail.sessionBoundUnset',
  homeUrl: 'openApp.field.homeUrl',
  //#else
  notSet: 'Not set',
  homeUrl: 'Home URL',
  //#endif
};

/** 开放应用详情：只有查看权限的人也能看到全部登记内容，且没有任何表单控件。 */
describe('OpenApplicationDetailSheet', () => {
  let fixture: ComponentFixture<OpenApplicationDetailSheet>;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      imports: [OpenApplicationDetailSheet],
      //#if (IncludeLocalization)
      providers: [...provideTranslocoTesting(['en'])],
      //#endif
    });
    // 先建好设置上下文（连带语言服务），否则首帧渲染途中创建它会让结构指令重入
    TestBed.inject(AccountPreferencesService);
    fixture = TestBed.createComponent(OpenApplicationDetailSheet);
    fixture.componentRef.setInput('open', true);
    await fixture.whenStable();
  });

  afterEach(() => fixture.destroy());

  const sheet = () => document.querySelector<HTMLElement>('[data-testid="open-app-sheet"]')!;
  const editButton = () =>
    sheet().querySelector<HTMLButtonElement>('[data-testid="open-app-sheet-edit"]');

  async function show(application: OpenApplicationOutputDto): Promise<void> {
    fixture.componentRef.setInput('application', application);
    await fixture.whenStable();
  }

  it('shows every registered value as text and offers no edit without the permission', async () => {
    await show(APPLICATION);

    const text = sheet().textContent;
    for (const value of [
      'Customer portal',
      'portal',
      'https://portal.example.test/',
      'https://portal.example.test/signin',
      'https://portal.example.test/signout',
      'ept:token',
      'gt:authorization_code',
      'PKCE',
      TEXT.notSet,
    ]) {
      expect(text).toContain(value);
    }
    expect(sheet().querySelector('input, select, textarea, [role="switch"]')).toBeNull();
    expect(editButton()).toBeNull();
  });

  it('emits the application id from the edit button', async () => {
    const edited: string[] = [];
    fixture.componentInstance.edit.subscribe((id) => edited.push(id));
    fixture.componentRef.setInput('canUpdate', true);
    await show(APPLICATION);

    editButton()!.click();
    expect(edited).toEqual(['portal-id']);
  });

  it('leaves out the web-only fields for a native application', async () => {
    await show({ ...APPLICATION, applicationType: 'native' });
    expect(sheet().textContent).not.toContain(TEXT.homeUrl);
  });
});
