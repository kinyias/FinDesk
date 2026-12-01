import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Alert,
  App,
  Button,
  Card,
  Input,
  InputNumber,
  Space,
  Switch,
  Tag,
} from 'antd';
import {
  CheckCircleOutlined,
  CloudDownloadOutlined,
  CloudUploadOutlined,
  FolderOpenOutlined,
  RollbackOutlined,
  SaveOutlined,
} from '@ant-design/icons';
import { apiEndpoints } from '../../api/endpoints';
import { getApiErrorMessage } from '../../api/httpClient';
import { desktopBridge } from '../../bridge/desktopBridge';
import { CompactDataTable } from '../../components/layout/CompactDataTable';
import { useAppConfigStore } from '../../stores/useAppConfigStore';
import type { BackupFileDto } from '../../types/api';
import { formatDateTime } from '../../utils/formatters';

function formatBytes(bytes: number): string {
  if (bytes >= 1024 * 1024) {
    return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
  }
  return `${Math.max(1, Math.round(bytes / 1024))} KB`;
}

export function BackupRestoreTab() {
  const { message, modal } = App.useApp();
  const queryClient = useQueryClient();
  const isDesktopShell = useAppConfigStore((s) => s.isDesktopShell);

  const [autoEnabled, setAutoEnabled] = useState(true);
  const [scheduleTime, setScheduleTime] = useState('22:00');
  const [pgBinPath, setPgBinPath] = useState('');
  const [primaryDir, setPrimaryDir] = useState('');
  const [secondaryDir, setSecondaryDir] = useState('');
  const [retentionDays, setRetentionDays] = useState(30);

  const statusQuery = useQuery({
    queryKey: ['backup-status'],
    queryFn: apiEndpoints.getBackupStatus,
  });

  useEffect(() => {
    const s = statusQuery.data?.settings;
    if (!s) return;
    setAutoEnabled(s.autoEnabled);
    setScheduleTime(s.scheduleTime);
    setPgBinPath(s.pgBinPath);
    setPrimaryDir(s.primaryDir);
    setSecondaryDir(s.secondaryDir);
    setRetentionDays(s.retentionDays);
  }, [statusQuery.data?.settings]);

  const saveSettingsMutation = useMutation({
    mutationFn: apiEndpoints.updateBackupSettings,
    onSuccess: () => {
      message.success('Đã lưu cấu hình sao lưu PostgreSQL.');
      void queryClient.invalidateQueries({ queryKey: ['backup-status'] });
      void queryClient.invalidateQueries({ queryKey: ['system-settings'] });
    },
    onError: (err) => {
      message.error(getApiErrorMessage(err, 'Không thể lưu cấu hình sao lưu.'));
    },
  });

  const backupNowMutation = useMutation({
    mutationFn: apiEndpoints.runManualBackup,
    onSuccess: (res) => {
      message.success(res.message);
      void queryClient.invalidateQueries({ queryKey: ['backup-status'] });
      void queryClient.invalidateQueries({ queryKey: ['audit-logs'] });
    },
    onError: (err) => {
      message.error(getApiErrorMessage(err, 'Sao lưu dữ liệu thất bại.'));
    },
  });

  const restoreMutation = useMutation({
    mutationFn: apiEndpoints.restoreBackup,
    onSuccess: (res) => {
      message.success(res.message, 6);
      void queryClient.invalidateQueries();
    },
    onError: (err) => {
      message.error(getApiErrorMessage(err, 'Khôi phục dữ liệu thất bại.'));
    },
  });

  const handleBrowseFolder = async (target: 'primary' | 'secondary') => {
    if (!isDesktopShell) {
      message.info('Chọn thư mục trực quan khả dụng khi chạy trên FinDesk Desktop App (WebView2). Vui lòng nhập đường dẫn trực tiếp trên máy chủ.');
      return;
    }

    const current = target === 'primary' ? primaryDir : secondaryDir;
    const picked = await desktopBridge.selectFolder(current);
    if (picked) {
      if (target === 'primary') {
        setPrimaryDir(picked);
      } else {
        setSecondaryDir(picked);
      }
    }
  };

  const handleConfirmRestore = (file: BackupFileDto) => {
    modal.confirm({
      title: 'Cảnh báo: Khôi phục Cơ sở dữ liệu 1-Click',
      icon: <RollbackOutlined className="text-red-600" />,
      content: (
        <div className="space-y-1.5 text-xs text-slate-600 pt-1">
          <p className="m-0">
            Bạn đang chuẩn bị khôi phục toàn bộ dữ liệu PostgreSQL từ bản sao lưu{' '}
            <strong className="text-slate-900">{file.fileName}</strong> (tạo lúc{' '}
            {formatDateTime(file.createdAt)}).
          </p>
          <p className="m-0 text-red-700 font-medium">
            Mọi giao dịch phát sinh sau thời điểm bản sao lưu này sẽ bị ghi đè. Hệ thống sẽ tạm
            khóa truy cập và ngắt các kết nối LAN trong vài giây để chạy <code>pg_restore</code>.
          </p>
        </div>
      ),
      okText: 'Xác nhận Khôi phục ngay',
      okButtonProps: { danger: true },
      cancelText: 'Hủy bỏ',
      onOk: async () => {
        await restoreMutation.mutateAsync(file.fileName);
      },
    });
  };

  const settings = statusQuery.data?.settings;
  const pgDumpReady = Boolean(settings?.resolvedPgDumpPath);

  return (
    <div className="space-y-4">
      <Card
        size="small"
        className="border-slate-200"
        title={
          <div className="flex flex-wrap items-center justify-between gap-2">
            <span className="text-sm font-semibold">
              Cấu hình Sao lưu Tự động PostgreSQL (pg_dump)
            </span>
            {pgDumpReady ? (
              <Tag color="green" icon={<CheckCircleOutlined />} className="m-0 text-[11px]">
                pg_dump sẵn sàng
              </Tag>
            ) : (
              <Tag color="red" className="m-0 text-[11px]">
                Chưa tìm thấy pg_dump.exe
              </Tag>
            )}
          </div>
        }
        extra={
          <Space>
            <Button
              size="small"
              icon={<SaveOutlined />}
              loading={saveSettingsMutation.isPending}
              onClick={() =>
                saveSettingsMutation.mutate({
                  autoEnabled,
                  scheduleTime,
                  pgBinPath: pgBinPath.trim() || null,
                  primaryDir: primaryDir.trim(),
                  secondaryDir: secondaryDir.trim() || null,
                  retentionDays,
                })
              }
            >
              Lưu cấu hình
            </Button>
            <Button
              size="small"
              type="primary"
              icon={<CloudUploadOutlined />}
              loading={backupNowMutation.isPending}
              onClick={() => backupNowMutation.mutate()}
            >
              Sao lưu ngay
            </Button>
          </Space>
        }
      >
        <div className="space-y-3">
          {!pgDumpReady && (
            <Alert
              type="warning"
              showIcon
              message="Chưa nhận diện được pg_dump.exe / pg_restore.exe"
              description="Vui lòng nhập đường dẫn tới thư mục PostgreSQL\16\bin hoặc file pg_dump.exe ở ô bên dưới."
            />
          )}

          <div className="grid grid-cols-1 md:grid-cols-3 gap-3">
            <div className="flex items-center justify-between bg-slate-50 border border-slate-200 rounded px-3 py-2">
              <div>
                <div className="text-xs font-semibold text-slate-800">Tự động sao lưu hằng ngày</div>
                <div className="text-[11px] text-slate-500">Nén .zip + tự xóa quá hạn</div>
              </div>
              <Switch checked={autoEnabled} onChange={setAutoEnabled} />
            </div>

            <div>
              <label className="block text-xs font-semibold text-slate-700 mb-1">
                Khung giờ sao lưu (HH:mm)
              </label>
              <Input
                value={scheduleTime}
                onChange={(e) => setScheduleTime(e.target.value)}
                placeholder="22:00"
              />
            </div>

            <div>
              <label className="block text-xs font-semibold text-slate-700 mb-1">
                Số ngày lưu giữ luân phiên
              </label>
              <InputNumber
                className="w-full"
                min={1}
                max={365}
                value={retentionDays}
                onChange={(v) => setRetentionDays(v ?? 30)}
              />
            </div>
          </div>

          <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
            <div>
              <label className="block text-xs font-semibold text-slate-700 mb-1">
                Thư mục lưu chính (trên Máy chủ)
              </label>
              <Space.Compact className="w-full">
                <Input
                  value={primaryDir}
                  onChange={(e) => setPrimaryDir(e.target.value)}
                  placeholder="C:\ProgramData\FinDesk\Backups"
                />
                <Button
                  icon={<FolderOpenOutlined />}
                  onClick={() => void handleBrowseFolder('primary')}
                >
                  Chọn
                </Button>
              </Space.Compact>
            </div>

            <div>
              <label className="block text-xs font-semibold text-slate-700 mb-1">
                Thư mục đồng bộ phụ (Ổ đĩa 2 / NAS / Google Drive / OneDrive)
              </label>
              <Space.Compact className="w-full">
                <Input
                  value={secondaryDir}
                  onChange={(e) => setSecondaryDir(e.target.value)}
                  placeholder="VD: D:\Backups\FinDesk hoặc G:\My Drive\FinDeskBackup"
                />
                <Button
                  icon={<FolderOpenOutlined />}
                  onClick={() => void handleBrowseFolder('secondary')}
                >
                  Chọn
                </Button>
              </Space.Compact>
            </div>
          </div>

          <div>
            <label className="block text-xs font-semibold text-slate-700 mb-1">
              Đường dẫn pg_dump.exe / thư mục bin PostgreSQL (để trống = tự dò trên máy chủ)
            </label>
            <Input
              value={pgBinPath}
              onChange={(e) => setPgBinPath(e.target.value)}
              placeholder={
                settings?.resolvedPgDumpPath
                  ? `Tự động phát hiện: ${settings.resolvedPgDumpPath}`
                  : 'C:\\Program Files\\PostgreSQL\\16\\bin\\pg_dump.exe'
              }
            />
          </div>
        </div>
      </Card>

      <Card
        size="small"
        className="border-slate-200"
        title={
          <div className="flex items-center justify-between">
            <span className="text-sm font-semibold">
              Danh sách bản sao lưu ({statusQuery.data?.backups.length ?? 0} bản gần nhất)
            </span>
            {statusQuery.data?.lastBackupAt && (
              <span className="text-xs text-slate-500 tabular-nums">
                Lần cuối: {formatDateTime(statusQuery.data.lastBackupAt)}
              </span>
            )}
          </div>
        }
      >
        <CompactDataTable<BackupFileDto>
          rowKey="fileName"
          loading={statusQuery.isLoading || restoreMutation.isPending}
          dataSource={statusQuery.data?.backups ?? []}
          pagination={{ pageSize: 15, size: 'small' }}
          locale={{ emptyText: 'Chưa có bản sao lưu nào. Nhấn "Sao lưu ngay" để tạo bản đầu tiên.' }}
          columns={[
            {
              title: 'Tên file sao lưu (.zip)',
              dataIndex: 'fileName',
              key: 'fileName',
              render: (name: string, r) => (
                <div>
                  <div className="font-mono text-xs font-semibold text-slate-900">{name}</div>
                  {r.migrationId && (
                    <div className="text-[11px] text-slate-400">Schema: {r.migrationId}</div>
                  )}
                </div>
              ),
            },
            {
              title: 'Thời điểm tạo',
              dataIndex: 'createdAt',
              key: 'createdAt',
              width: 150,
              render: (iso: string) => (
                <span className="tabular-nums text-xs text-slate-600">{formatDateTime(iso)}</span>
              ),
            },
            {
              title: 'Nguồn',
              dataIndex: 'triggerType',
              key: 'triggerType',
              width: 115,
              render: (t: string) =>
                t === 'Scheduled' ? (
                  <Tag color="blue" className="m-0">
                    Tự động 22h
                  </Tag>
                ) : (
                  <Tag color="default" className="m-0">
                    Thủ công
                  </Tag>
                ),
            },
            {
              title: <div className="text-right">Dung lượng</div>,
              dataIndex: 'sizeBytes',
              key: 'sizeBytes',
              width: 105,
              align: 'right',
              render: (size: number) => (
                <span className="tabular-nums text-xs font-medium">{formatBytes(size)}</span>
              ),
            },
            {
              title: 'Đồng bộ phụ',
              dataIndex: 'syncedToSecondary',
              key: 'syncedToSecondary',
              width: 115,
              render: (synced: boolean) =>
                synced ? (
                  <Tag color="green" className="m-0">
                    Đã sync phụ
                  </Tag>
                ) : (
                  <Tag color="default" className="m-0">
                    Chỉ thư mục chính
                  </Tag>
                ),
            },
            {
              title: 'Thao tác',
              key: 'actions',
              width: 215,
              align: 'right',
              render: (_: unknown, r) => (
                <Space size={6}>
                  <Button
                    size="small"
                    icon={<CloudDownloadOutlined />}
                    onClick={() => void apiEndpoints.downloadBackupZip(r.fileName)}
                  >
                    Tải về
                  </Button>
                  <Button
                    size="small"
                    danger
                    icon={<RollbackOutlined />}
                    loading={restoreMutation.isPending}
                    onClick={() => handleConfirmRestore(r)}
                  >
                    Khôi phục
                  </Button>
                </Space>
              ),
            },
          ]}
        />
      </Card>
    </div>
  );
}
