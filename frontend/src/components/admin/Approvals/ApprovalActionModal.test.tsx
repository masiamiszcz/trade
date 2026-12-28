import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import type { AdminRequest, AdminRequestComment } from '../../../types/admin';
import { ApprovalActionModal } from './ApprovalActionModal';

const request: AdminRequest = {
  id: 'request-1',
  entityType: 'Instrument',
  requestedByAdminId: 'requesting-admin',
  action: 'Block',
  status: 'Pending',
  createdAtUtc: '2026-01-01T10:00:00Z',
};

const existingComment: AdminRequestComment = {
  id: 'comment-1',
  adminRequestId: request.id,
  authorAdminId: 'admin-1',
  authorUserName: 'admin.one',
  authorDisplayName: 'Admin One',
  text: 'Sprawdzam wniosek.',
  kind: 'Discussion',
  createdAtUtc: '2026-01-01T10:01:00Z',
};

describe('ApprovalActionModal comments', () => {
  it('loads and displays comment authors and history', async () => {
    const onGetComments = vi.fn().mockResolvedValue([existingComment]);

    render(
      <ApprovalActionModal
        request={request}
        onApprove={vi.fn()}
        onReject={vi.fn()}
        onComment={vi.fn()}
        onGetComments={onGetComments}
        onClose={vi.fn()}
        readOnlyMode
      />,
    );

    expect(await screen.findByText('Sprawdzam wniosek.')).toBeInTheDocument();
    expect(screen.getByText('Admin One')).toBeInTheDocument();
    expect(onGetComments).toHaveBeenCalledWith(request.id);
  });

  it('adds a saved comment to the visible history', async () => {
    const savedComment: AdminRequestComment = {
      ...existingComment,
      id: 'comment-2',
      text: 'Zapisany komentarz.',
      authorUserName: 'admin.two',
      authorDisplayName: 'Admin Two',
    };
    const onComment = vi.fn().mockResolvedValue(savedComment);

    render(
      <ApprovalActionModal
        request={request}
        onApprove={vi.fn()}
        onReject={vi.fn()}
        onComment={onComment}
        onGetComments={vi.fn().mockResolvedValue([existingComment])}
        onClose={vi.fn()}
      />,
    );

    await screen.findByText('Sprawdzam wniosek.');
    fireEvent.change(screen.getByPlaceholderText('Napisz komentarz...'), {
      target: { value: 'Zapisany komentarz.' },
    });
    fireEvent.click(screen.getByRole('button', { name: '💬 Dodaj Komentarz' }));

    expect(await screen.findByText('Zapisany komentarz.')).toBeInTheDocument();
    expect(screen.getByText('Admin Two')).toBeInTheDocument();
    await waitFor(() => expect(onComment).toHaveBeenCalledWith(request.id, 'Zapisany komentarz.'));
  });
});
