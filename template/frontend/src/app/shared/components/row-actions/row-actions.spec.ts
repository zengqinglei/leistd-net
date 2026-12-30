import { Component, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
//#if (IncludeLocalization)
import { TranslocoTestingModule } from '@jsverse/transloco';
//#endif
import { provideIcons } from '@ng-icons/core';
import { lucideCircle } from '@ng-icons/lucide';
import { page, userEvent } from 'vitest/browser';

import { readRowMenu } from '../../utils/row-menu.testing';
import { RowAction, RowActions } from './row-actions';

@Component({
  imports: [RowActions],
  providers: [provideIcons({ lucideCircle })],
  template: `<app-row-actions name="Acme" [actions]="actions()" />`,
})
class Host {
  readonly actions = signal<RowAction[]>([]);
}

describe('RowActions', () => {
  let fixture: ComponentFixture<Host>;
  const host = () => fixture.nativeElement as HTMLElement;
  const settle = () => fixture.whenStable();
  const flat = () =>
    [...host().querySelectorAll<HTMLElement>('[data-row-action]')].map(
      (button) => button.dataset['rowAction'],
    );
  const button = (id: string) =>
    host().querySelector<HTMLButtonElement>(`[data-row-action="${id}"]`)!;
  const item = (id: string) =>
    document.querySelector<HTMLButtonElement>(`hlm-dropdown-menu [data-row-action="${id}"]`)!;
  const action = (id: string, extra: Partial<RowAction> = {}): RowAction => ({
    id,
    label: `Label ${id}`,
    icon: 'lucideCircle',
    run: () => undefined,
    ...extra,
  });

  async function show(...actions: RowAction[]): Promise<void> {
    fixture.componentInstance.actions.set(actions);
    await settle();
  }
  async function openMenu(): Promise<void> {
    await userEvent.click(button('menu'));
    await expect.poll(() => document.querySelector('hlm-dropdown-menu')).not.toBeNull();
    await settle();
  }

  beforeEach(async () => {
    await page.viewport(1280, 800);
    await TestBed.configureTestingModule({
      // prettier-ignore
      imports: [
        Host,
        //#if (IncludeLocalization)
        TranslocoTestingModule.forRoot({
          langs: { en: {} },
          translocoConfig: { availableLangs: ['en'], defaultLang: 'en', missingHandler: { logMissingKey: false } },
        }),
        //#endif
      ],
    }).compileComponents();
    fixture = TestBed.createComponent(Host);
    await settle();
  });
  afterEach(() => fixture.destroy());

  it('lays out up to three actions flat, destructive ones last, and renders nothing without actions', async () => {
    expect(flat()).toEqual([]);

    await show(action('delete', { destructive: true }), action('edit'), action('share'));
    expect(flat()).toEqual(['edit', 'share', 'delete']);
  });

  it('keeps two flat and puts the rest behind a separator in the menu', async () => {
    await show(
      action('edit'),
      action('share'),
      action('copy'),
      action('delete', { destructive: true }),
    );
    expect(flat()).toEqual(['edit', 'share', 'menu']);
    expect(await readRowMenu(button('menu'), settle)).toEqual(['copy', '|', '!delete']);
  });

  it('draws no separator when the menu starts with a destructive action', async () => {
    await show(
      action('edit'),
      action('disable', { destructive: true, menuOnly: true }),
      action('delete', { destructive: true, menuOnly: true }),
    );
    expect(flat()).toEqual(['edit', 'menu']);
    expect(await readRowMenu(button('menu'), settle)).toEqual(['!disable', '!delete']);
  });

  it('collects every action into the menu below sm', async () => {
    await show(action('edit'), action('delete', { destructive: true }));
    await page.viewport(390, 844);

    await expect.poll(flat).toEqual(['menu']);
    expect(await readRowMenu(button('menu'), settle)).toEqual(['edit', '|', '!delete']);
  });

  it('names every button after its row and runs the chosen action', async () => {
    const ran: string[] = [];
    await show(
      action('edit', { run: () => ran.push('edit') }),
      action('archive', { menuOnly: true, run: () => ran.push('archive') }),
    );
    expect(button('edit').getAttribute('aria-label')).toBe('Label edit - Acme');
    expect(button('menu').getAttribute('aria-label')).toMatch(/ - Acme$/);

    button('edit').click();
    await openMenu();
    item('archive').click();
    expect(ran).toEqual(['edit', 'archive']);
  });

  it('explains a disabled flat action on hover, on focus and in its name', async () => {
    await show(action('delete', { disabledReason: 'Built-in' }));

    expect(button('delete').disabled).toBe(true);
    expect(button('delete').getAttribute('aria-label')).toBe('Label delete - Acme - Built-in');
    const wrapper = button('delete').parentElement!;
    expect(wrapper.tabIndex).toBe(0);
    wrapper.focus();
    await expect
      .poll(() => document.querySelector('[role="tooltip"]')?.textContent)
      .toContain('Built-in');
  });

  it('writes a reason shared by several menu items once and a unique one under its item', async () => {
    await page.viewport(390, 844);
    await show(
      action('edit', { disabledReason: 'Protected' }),
      action('unlock'),
      action('disable', { destructive: true, disabledReason: 'Protected' }),
      action('delete', { destructive: true, disabledReason: 'In use' }),
    );
    await expect.poll(flat).toEqual(['menu']);
    await openMenu();

    const menu = document.querySelector('hlm-dropdown-menu')!;
    expect(menu.textContent!.split('Protected')).toHaveLength(2);
    const describe = (id: string) =>
      document.getElementById(item(id).getAttribute('aria-describedby') ?? '')?.textContent?.trim();
    expect(describe('edit')).toBe('Protected');
    expect(describe('disable')).toBe('Protected');
    expect(describe('delete')).toBe('In use');
    expect(item('unlock').hasAttribute('aria-describedby')).toBe(false);
    expect(item('unlock').disabled).toBe(false);
  });

  it('shows progress on the button that stays visible while an action runs', async () => {
    await show(action('retry', { busy: true }));
    expect(button('retry').disabled).toBe(true);
    expect(button('retry').querySelector('hlm-spinner')).not.toBeNull();

    await show(action('edit'), action('reset', { menuOnly: true, busy: true }));
    expect(button('menu').disabled).toBe(true);
    expect(button('menu').querySelector('hlm-spinner')).not.toBeNull();
  });
});
