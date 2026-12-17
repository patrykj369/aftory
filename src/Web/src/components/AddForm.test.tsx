// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import { AddForm } from './AddForm';

afterEach(cleanup);

describe('AddForm', () => {
  it('starts folded and opens from its button', () => {
    const { container } = render(
      <AddForm label="Add product">
        <input aria-label="Name" />
      </AddForm>,
    );
    const details = container.querySelector('details');
    expect(details?.open).toBe(false);
    fireEvent.click(screen.getByText('Add product'));
    expect(details?.open).toBe(true);
    expect(screen.getByLabelText('Name')).toBeTruthy();
  });

  it('can start open', () => {
    const { container } = render(
      <AddForm label="Add product" defaultOpen>
        <span>body</span>
      </AddForm>,
    );
    expect(container.querySelector('details')?.open).toBe(true);
  });
});
