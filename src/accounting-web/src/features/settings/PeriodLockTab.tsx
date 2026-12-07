import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Alert,
  App,
  Button,
  Card,
  DatePicker,
  Input,
  Modal,
  Space,
  Tag,
} from 'antd';
import { LockOutlined, UnlockOutlined } from '@ant-design/icons';
import dayjs, { type Dayjs } from 'dayjs';
import { apiEndpoints } from '../../api/endpoints';
import { getApiErrorMessage } from '../../api/httpClient';
import { CompactDataTable } from '../../components/layout/CompactDataTable';
import { useAuthStore } from '../../stores/useAuthStore';
import type { PeriodLockDto } from '../../types/api';
import { formatDateTime } from '../../utils/formatters';

export function PeriodLockTab() {
  const { message, modal } = App.useApp();
  const queryClient = useQueryClient();
  const currentUser = useAuthStore((s) => s.user);
  const canManageLock =
    currentUser?.role === 'Admin' || currentUser?.role === 'Accountant';

  const [selectedDate, setSelectedDate] = useState<Dayjs | null>(
    dayjs().subtract(1, 'month').endOf('month'),
  );
  const [notes, setNotes] = useState('');
  const [unlockModalOpen, setUnlockModalOpen] = useState(false);
  const [unlockReason, setUnlockReason] = useState('');

  const statusQuery = useQuery({
    queryKey: ['period-lock-status'],
    queryFn: apiEndpoints.getPeriodLockStatus,
  });

  const lockMutation = useMutation({
    mutationFn: apiEndpoints.lockPeriod,
    onSuccess: (created) => {
      message.success(
        `Đã khóa sổ kế toán đến hết ngày ${dayjs(created.lockDate).format('DD/MM/YYYY')}.`,
      );
      setNotes('');
      void queryClient.invalidateQueries({ queryKey: ['period-lock-status'] });
      void queryClient.invalidateQueries({ queryKey: ['audit-logs'] });
      void queryClient.invalidateQueries({ queryKey: ['inventory-summary-report'] });
      void queryClient.invalidateQueries({ queryKey: ['product-stock-card'] });
      void queryClient.invalidateQueries({ queryKey: ['debt-summary-report'] });
      void queryClient.invalidateQueries({ queryKey: ['partner-debt-ledger'] });
      void queryClient.invalidateQueries({ queryKey: ['cash-vouchers'] });
    },
    onError: (err) => {
      message.error(getApiErrorMessage(err, 'Không thể khóa sổ kế toán.'));
    },
  });

  const unlockMutation = useMutation({
    mutationFn: apiEndpoints.unlockPeriod,
    onSuccess: () => {
      message.success('Đã mở khóa sổ kế toán hiện tại.');
      setUnlockModalOpen(false);
      setUnlockReason('');
      void queryClient.invalidateQueries({ queryKey: ['period-lock-status'] });
      void queryClient.invalidateQueries({ queryKey: ['audit-logs'] });
      void queryClient.invalidateQueries({ queryKey: ['inventory-summary-report'] });
      void queryClient.invalidateQueries({ queryKey: ['product-stock-card'] });
      void queryClient.invalidateQueries({ queryKey: ['debt-summary-report'] });
      void queryClient.invalidateQueries({ queryKey: ['partner-debt-ledger'] });
      void queryClient.invalidateQueries({ queryKey: ['cash-vouchers'] });
    },
    onError: (err) => {
      message.error(getApiErrorMessage(err, 'Không thể mở khóa sổ kế toán.'));
    },
  });

  const handleConfirmLock = () => {
    if (!selectedDate) {
      message.warning('Vui lòng chọn ngày khóa sổ.');
      return;
    }

    const formatted = selectedDate.format('DD/MM/YYYY');
    modal.confirm({
      title: 'Xác nhận Khóa sổ kế toán',
      icon: <LockOutlined className="text-amber-600" />,
      content: (
        <div className="space-y-1.5 text-xs text-slate-600 pt-1">
          <p className="m-0">
            Sau khi khóa sổ đến hết ngày <strong className="text-slate-900">{formatted}</strong>, hệ
            thống sẽ <strong>chặn mọi thao tác Tạo / Sửa / Hủy</strong> đối với Hóa đơn bán hàng,
            Phiếu nhập hàng, Trả hàng và Phiếu thu chi có ngày chứng từ{' '}
            <code>&le; {formatted}</code>.
          </p>
          <p className="m-0">Mọi thay đổi mốc khóa sổ đều được ghi vào Nhật ký thao tác hệ thống.</p>
        </div>
      ),
      okText: 'Xác nhận khóa sổ',
      cancelText: 'Hủy',
      onOk: async () => {
        await lockMutation.mutateAsync({
          lockDate: selectedDate.format('YYYY-MM-DD'),
          notes: notes.trim() || null,
        });
      },
    });
  };

  const activeLock = statusQuery.data?.activeLock;
  const latestSnapshot = statusQuery.data?.latestSnapshot;
  const currentLockLabel = activeLock
    ? dayjs(activeLock.lockDate).format('DD/MM/YYYY')
    : null;

  return (
    <div className="space-y-4">
      <Card size="small" className="border-slate-200">
        <div className="space-y-3">
          {currentLockLabel ? (
            <Alert
              type="warning"
              showIcon
              icon={<LockOutlined />}
              message={
                <span className="font-semibold">
                  Kỳ kế toán đang được KHÓA SỔ đến hết ngày {currentLockLabel}
                </span>
              }
              description={
                <div className="space-y-1">
                  <div>
                    Khóa bởi {activeLock?.lockedByUserName ?? '—'} lúc {formatDateTime(activeLock?.lockedAt)}.{' '}
                    {activeLock?.notes ? `Ghi chú: ${activeLock.notes}` : ''}
                  </div>
                  {latestSnapshot && (
                    <div className="flex flex-wrap items-center gap-1.5 text-xs text-slate-600 pt-0.5">
                      <Tag color="blue" className="m-0">
                        Snapshot số dư kỳ {dayjs(latestSnapshot.lockDate).format('DD/MM/YYYY')}
                      </Tag>
                      <span>
                        Kho: <strong>{latestSnapshot.inventoryRowCount}</strong> mã · Công nợ:{' '}
                        <strong>{latestSnapshot.debtRowCount}</strong> dòng · Sổ quỹ:{' '}
                        <strong>{latestSnapshot.cashRowCount}</strong> tài khoản (tạo lúc{' '}
                        {formatDateTime(latestSnapshot.generatedAt)})
                      </span>
                    </div>
                  )}
                </div>
              }
              action={
                canManageLock && (
                  <Button
                    size="small"
                    danger
                    icon={<UnlockOutlined />}
                    onClick={() => setUnlockModalOpen(true)}
                  >
                    Mở khóa sổ
                  </Button>
                )
              }
            />
          ) : (
            <Alert
              type="info"
              showIcon
              message="Hiện tại chưa có kỳ khóa sổ kế toán nào đang hiệu lực"
              description="Các chứng từ ở mọi mốc thời gian đều đang được phép ghi nhận. Nên chốt khóa sổ sau khi đối soát xong cuối tháng hoặc cuối quý."
            />
          )}

          {canManageLock && (
            <div className="grid grid-cols-1 md:grid-cols-12 gap-3 items-end pt-1">
              <div className="md:col-span-3">
                <label className="block text-xs font-semibold text-slate-700 mb-1">
                  Ngày khóa sổ mới (đến hết ngày)
                </label>
                <DatePicker
                  className="w-full"
                  format="DD/MM/YYYY"
                  value={selectedDate}
                  disabledDate={(d) => d.isAfter(dayjs().endOf('day'))}
                  onChange={setSelectedDate}
                />
              </div>

              <div className="md:col-span-6">
                <label className="block text-xs font-semibold text-slate-700 mb-1">
                  Ghi chú chốt kỳ (tùy chọn)
                </label>
                <Input
                  placeholder="VD: Đã đối soát công nợ & kho tháng trước..."
                  value={notes}
                  onChange={(e) => setNotes(e.target.value)}
                  maxLength={500}
                />
              </div>

              <div className="md:col-span-3 flex justify-end">
                <Button
                  type="primary"
                  icon={<LockOutlined />}
                  loading={lockMutation.isPending}
                  onClick={handleConfirmLock}
                  block
                >
                  Chốt & Khóa sổ
                </Button>
              </div>
            </div>
          )}
        </div>
      </Card>

      <Card
        size="small"
        title={<span className="text-sm font-semibold">Lịch sử Khóa / Mở khóa sổ kế toán</span>}
        className="border-slate-200"
      >
        <CompactDataTable<PeriodLockDto>
          rowKey="id"
          loading={statusQuery.isLoading}
          dataSource={statusQuery.data?.history ?? []}
          pagination={{ pageSize: 10, size: 'small' }}
          locale={{ emptyText: 'Chưa có lịch sử khóa sổ.' }}
          columns={[
            {
              title: 'Ngày khóa sổ',
              dataIndex: 'lockDate',
              key: 'lockDate',
              width: 130,
              render: (d: string) => (
                <span className="font-semibold tabular-nums text-slate-900">
                  {dayjs(d).format('DD/MM/YYYY')}
                </span>
              ),
            },
            {
              title: 'Trạng thái',
              dataIndex: 'isActive',
              key: 'isActive',
              width: 130,
              render: (active: boolean) =>
                active ? (
                  <Tag color="gold" icon={<LockOutlined />} className="m-0">
                    Đang khóa
                  </Tag>
                ) : (
                  <Tag color="default" className="m-0">
                    Đã mở / Thay thế
                  </Tag>
                ),
            },
            {
              title: 'Người khóa & Thời điểm',
              key: 'lockedBy',
              width: 220,
              render: (_: unknown, r) => (
                <div className="text-xs">
                  <div className="font-medium text-slate-800">{r.lockedByUserName}</div>
                  <div className="text-[11px] text-slate-500 tabular-nums">
                    {formatDateTime(r.lockedAt)}
                  </div>
                </div>
              ),
            },
            {
              title: 'Ghi chú',
              dataIndex: 'notes',
              key: 'notes',
              render: (val: string | null) => val || '—',
            },
            {
              title: 'Mở khóa / Lý do',
              key: 'unlock',
              render: (_: unknown, r) =>
                r.unlockedAt ? (
                  <div className="text-xs text-slate-600">
                    <div>{r.unlockReason || '—'}</div>
                    <div className="text-[11px] text-slate-400 tabular-nums">
                      {formatDateTime(r.unlockedAt)}
                    </div>
                  </div>
                ) : (
                  '—'
                ),
            },
          ]}
        />
      </Card>

      <Modal
        title="Xác nhận Mở khóa sổ kế toán"
        open={unlockModalOpen}
        destroyOnHidden
        onCancel={() => {
          setUnlockModalOpen(false);
          setUnlockReason('');
        }}
        footer={
          <Space>
            <Button onClick={() => setUnlockModalOpen(false)}>Hủy</Button>
            <Button
              type="primary"
              danger
              loading={unlockMutation.isPending}
              disabled={!unlockReason.trim()}
              onClick={() => unlockMutation.mutate(unlockReason.trim())}
            >
              Xác nhận Mở khóa
            </Button>
          </Space>
        }
      >
        <div className="space-y-2.5 pt-2">
          <Alert
            type="warning"
            showIcon
            message={`Đang chuẩn bị mở khóa mốc ${currentLockLabel ?? ''}.`}
            description="Người dùng sẽ có thể nhập/sửa lại chứng từ quá khứ cho đến khi bạn khóa sổ lại."
          />
          <div>
            <label className="block text-xs font-semibold text-slate-700 mb-1">
              Lý do mở khóa sổ (bắt buộc):
            </label>
            <Input.TextArea
              rows={3}
              maxLength={500}
              placeholder="VD: Bổ sung phiếu nhập điều chỉnh hóa đơn sót tháng trước..."
              value={unlockReason}
              onChange={(e) => setUnlockReason(e.target.value)}
            />
          </div>
        </div>
      </Modal>
    </div>
  );
}
