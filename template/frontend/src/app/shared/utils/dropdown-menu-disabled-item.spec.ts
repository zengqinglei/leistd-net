import { ChangeDetectionStrategy, Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { HlmButtonImports } from '@spartan-ng/helm/button';
import { HlmDropdownMenuImports } from '@spartan-ng/helm/dropdown-menu';
import { HlmSheetImports } from '@spartan-ng/helm/sheet';
import { userEvent } from 'vitest/browser';

/**
 * 置灰的菜单项仍能获得焦点（helm 定制，见 docs/standards/frontend-spartan.md）：键盘走得进首项置灰的菜单，
 * 读屏读得到原因，全部置灰时 Esc 也只关菜单，不连带关掉所在的抽屉；但点按与回车都不执行。
 */
@Component({
  selector: 'app-test-host',
  imports: [HlmButtonImports, HlmDropdownMenuImports, HlmSheetImports],
  template: `
    <hlm-sheet [state]="sheet()" (closed)="sheet.set('closed')">
      <hlm-sheet-content *hlmSheetPortal>
        <h2 hlmSheetTitle>Details</h2>
        <button hlmBtn data-testid="trigger" [hlmDropdownMenuTrigger]="menu">Actions</button>
      </hlm-sheet-content>
    </hlm-sheet>
    <ng-template #menu>
      <hlm-dropdown-menu>
        <button hlmDropdownMenuItem disabled (click)="ran.push('edit')">Edit</button>
        <button hlmDropdownMenuItem [disabled]="allDisabled()" (click)="ran.push('delete')">
          Delete
        </button>
      </hlm-dropdown-menu>
    </ng-template>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class TestHost {
  readonly sheet = signal<'open' | 'closed'>('open');
  readonly allDisabled = signal(true);
  readonly ran: string[] = [];
}

/** 带子菜单的项：置灰时方向键不能把子菜单打开。 */
@Component({
  selector: 'app-sub-menu-host',
  imports: [HlmButtonImports, HlmDropdownMenuImports],
  template: `
    <button hlmBtn data-testid="trigger" [hlmDropdownMenuTrigger]="menu">Actions</button>
    <ng-template #menu>
      <hlm-dropdown-menu>
        <button hlmDropdownMenuItem [disabled]="disabled()" [hlmDropdownMenuSubTrigger]="sub">
          Share
        </button>
        <button hlmDropdownMenuItem>Rename</button>
      </hlm-dropdown-menu>
    </ng-template>
    <ng-template #sub>
      <hlm-dropdown-menu-sub>
        <button hlmDropdownMenuItem>Email</button>
      </hlm-dropdown-menu-sub>
    </ng-template>
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
class SubMenuHost {
  readonly disabled = signal(true);
}

describe('dropdown menu disabled items', () => {
  const menu = () => document.querySelector('hlm-dropdown-menu');
  const focused = () => document.activeElement?.textContent?.trim();

  async function open(allDisabled: boolean) {
    const fixture = TestBed.createComponent(TestHost);
    fixture.componentInstance.allDisabled.set(allDisabled);
    await fixture.whenStable();
    const trigger = () => document.querySelector<HTMLElement>('[data-testid="trigger"]');
    await expect.poll(trigger).not.toBeNull();
    trigger()!.focus();
    await userEvent.keyboard('{Enter}');
    await expect.poll(menu).not.toBeNull();
    return fixture;
  }

  it('closes only the menu on Escape when every item is disabled', async () => {
    const fixture = await open(true);

    await userEvent.keyboard('{Escape}');
    await expect.poll(menu).toBeNull();
    await fixture.whenStable();
    expect(fixture.componentInstance.sheet()).toBe('open');

    await userEvent.keyboard('{Escape}');
    await expect.poll(() => fixture.componentInstance.sheet()).toBe('closed');
  });

  it('reaches the enabled items by keyboard past a disabled first one', async () => {
    const fixture = await open(false);
    await expect.poll(focused).toBe('Edit');

    await userEvent.keyboard('{ArrowDown}');
    expect(focused()).toBe('Delete');
    await userEvent.keyboard('{Enter}');
    expect(fixture.componentInstance.ran).toEqual(['delete']);
  });

  it('runs nothing when a disabled item is activated', async () => {
    const fixture = await open(true);
    await expect.poll(focused).toBe('Edit');
    const item = document.activeElement as HTMLElement;
    expect(item.getAttribute('aria-disabled')).toBe('true');

    await userEvent.keyboard('{Enter}');
    await userEvent.keyboard(' ');
    item.click();
    expect(fixture.componentInstance.ran).toEqual([]);
    expect(menu()).not.toBeNull();
  });

  it('opens a submenu from the keyboard only while its item is enabled', async () => {
    const fixture = TestBed.createComponent(SubMenuHost);
    await fixture.whenStable();
    const subMenu = () => document.querySelector('hlm-dropdown-menu-sub');
    (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>('button')!.focus();
    await userEvent.keyboard('{Enter}');
    await expect.poll(focused).toBe('Share');

    await userEvent.keyboard('{ArrowRight}');
    await userEvent.keyboard('{Enter}');
    await fixture.whenStable();
    expect(subMenu()).toBeNull();
    await userEvent.keyboard('{ArrowDown}');
    expect(focused()).toBe('Rename');

    fixture.componentInstance.disabled.set(false);
    await fixture.whenStable();
    await userEvent.keyboard('{ArrowUp}{ArrowRight}');
    await expect.poll(subMenu).not.toBeNull();
    await userEvent.keyboard('{Escape}{Escape}');
    await expect.poll(menu).toBeNull();
  });
});
