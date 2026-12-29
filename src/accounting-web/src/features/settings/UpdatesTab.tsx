import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Alert, Button, Card, Checkbox, Popconfirm, Space, Tag, Typography, message } from 'antd';
import {
  CheckCircleOutlined,
  CloudDownloadOutlined,
  CopyOutlined,
  RocketOutlined,
  SyncOutlined,
} from '@ant-design/icons';
import { apiEndpoints } from '../../api/endpoints';
import { getApiErrorMessage } from '../../api/httpClient';
import { useAppConfigStore } from '../../stores/useAppConfigStore';
import type { UpdateCheckResultDto } from '../../types/api';
import { formatDateTime } from '../../utils/formatters';

function formatBytes(bytes: number | null | undefined): string {
  if (!bytes || bytes <= 0) return '—';
  const mb = bytes / (1024 * 1024);
  if (mb >= 1) return `${mb.toFixed(1)} MB`;
  return `${(bytes / 1024).toFixed(0)} KB`;
}

export function UpdatesTab() {
  const queryClient = useQueryClient();
  const serverUrl = useAppConfigStore((s) => s.serverUrl);
  const [checkResult, setCheckResult] = useState<UpdateCheckResultDto | null>(null);
  const [includeClient, setIncludeClient] = useState(true);

  const versionQuery = useQuery({
    queryKey: ['app-version'],
    queryFn: apiEndpoints.getAppVersion,
  });

  const checkMutation = useMutation({
    mutationFn: apiEndpoints.checkForUpdates,
    onSuccess: (data) => {
      setCheckResult(data);
      if (data.hasUpdate) {
        message.info(`Đã có phiên bản mới: FinDesk v${data.latestVersion}`);
      } else {
        message.success(`FinDesk đang ở phiên bản mới nhất (v${data.currentVersion}).`);
      }
    },
    onError: (err) => message.error(getApiErrorMessage(err, 'Không kiểm tra được bản cập nhật.')),
  });

  const downloadMutation = useMutation({
    mutationFn: () => apiEndpoints.downloadUpdate(includeClient),
    onSuccess: (res) => {
      message.success(res.message);
      void queryClient.invalidateQueries({ queryKey: ['app-version'] });
      setCheckResult((prev) =>
        prev
          ? {
              ...prev,
              isServerCached: true,
              isClientCached: prev.isClientCached || res.clientDownloaded,
            }
          : prev,
      );
    },
    onError: (err) => message.error(getApiErrorMessage(err, 'Tải bản cập nhật thất bại.')),
  });

  const applyMutation = useMutation({
    mutationFn: () => apiEndpoints.applyServerUpdate(false),
    onSuccess: (res) => {
      message.success(res.message, 8);
    },
    onError: (err) => message.error(getApiErrorMessage(err, 'Không thể áp dụng bản cập nhật.')),
  });

  const versionInfo = versionQuery.data;
  const clientInstallerUrl = `${serverUrl.replace(/\/$/, '')}/api/updates/client-installer`;
  const serverReadyToApply =
    Boolean(versionInfo?.isServerInstallerCached) || Boolean(checkResult?.isServerCached);

  const handleCopyClientUrl = async () => {
    try {
      await navigator.clipboard.writeText(clientInstallerUrl);
      message.success('Đã sao chép đường dẫn tải ClientSetup.exe.');
    } catch {
      message.warning('Không thể sao chép tự động, vui lòng bôi đen và copy thủ công.');
    }
  };

  return (
    <div className="grid grid-cols-1 lg:grid-cols-2 gap-4 items-start">
      <Card
        size="small"
        title={
          <span className="flex items-center gap-2 text-sm font-semibold">
            <SyncOutlined className="text-[#0070F4]" />
            Cập nhật FinDesk Server (GitHub Releases)
          </span>
        }
        extra={
          <Button
            type="primary"
            size="small"
            icon={<SyncOutlined spin={checkMutation.isPending} />}
            loading={checkMutation.isPending}
            onClick={() => checkMutation.mutate()}
          >
            Kiểm tra cập nhật
          </Button>
        }
      >
        <div className="space-y-3 text-xs">
          <div className="grid grid-cols-2 gap-2 bg-slate-50 border border-slate-200 rounded p-3">
            <div>
              <div className="text-slate-500">Phiên bản máy chủ hiện tại</div>
              <div className="font-semibold text-slate-900 mt-0.5 text-sm">
                v{versionInfo?.serverVersion ?? '—'}
              </div>
            </div>
            <div>
              <div className="text-slate-500">Trạng thái gói cập nhật trên máy chủ</div>
              <div className="mt-0.5">
                {versionInfo?.isServerInstallerCached ? (
                  <Tag color="green" className="m-0">
                    Đã tải v{versionInfo.cachedVersion}
                  </Tag>
                ) : (
                  <Tag className="m-0">Chưa tải sẵn</Tag>
                )}
              </div>
            </div>
            <div className="col-span-2">
              <div className="text-slate-500">Nguồn kiểm tra (latest.json)</div>
              <div className="font-mono text-[11px] text-[#0070F4] break-all mt-0.5">
                {versionInfo?.manifestUrl ?? '—'}
              </div>
            </div>
          </div>

          {checkResult && !checkResult.hasUpdate && (
            <Alert
              type="success"
              showIcon
              icon={<CheckCircleOutlined />}
              message={`Hệ thống đang ở phiên bản mới nhất (v${checkResult.currentVersion})`}
              description={`Kiểm tra lúc ${formatDateTime(checkResult.checkedAtUtc)}`}
            />
          )}

          {checkResult && checkResult.hasUpdate && (
            <Alert
              type="info"
              showIcon
              message={
                <span className="font-semibold">
                  Có bản cập nhật mới: v{checkResult.latestVersion}
                  {checkResult.releasedAt ? ` (${formatDateTime(checkResult.releasedAt)})` : ''}
                </span>
              }
              description={
                <div className="space-y-2 mt-1">
                  <div className="whitespace-pre-line text-xs text-slate-700 bg-white/80 border border-blue-100 rounded p-2">
                    {checkResult.releaseNotes || 'Không có ghi chú phiên bản.'}
                  </div>
                  <div className="flex flex-wrap gap-3 text-[11px] text-slate-600">
                    <span>
                      <strong>Server:</strong> {checkResult.server.fileName} (
                      {formatBytes(checkResult.server.sizeBytes)})
                    </span>
                    {checkResult.client && (
                      <span>
                        <strong>Client:</strong> {checkResult.client.fileName} (
                        {formatBytes(checkResult.client.sizeBytes)})
                      </span>
                    )}
                  </div>
                </div>
              }
            />
          )}

          {checkResult && (
            <Checkbox
              checked={includeClient}
              disabled={!checkResult.client}
              onChange={(e) => setIncludeClient(e.target.checked)}
            >
              Tải kèm <code>ClientSetup.exe</code> về máy chủ để các máy trạm LAN cập nhật nội bộ
            </Checkbox>
          )}

          <Space wrap>
            <Button
              icon={<CloudDownloadOutlined />}
              loading={downloadMutation.isPending}
              disabled={!checkResult}
              onClick={() => downloadMutation.mutate()}
            >
              Tải bản cập nhật
            </Button>

            <Popconfirm
              title="Sao lưu & Cập nhật FinDesk Server?"
              description="Hệ thống sẽ tự động sao lưu PostgreSQL trước khi chạy cài đặt ngầm. Các máy trạm LAN sẽ tạm gián đoạn trong lúc máy chủ khởi động lại."
              okText="Cập nhật ngay"
              cancelText="Hủy"
              onConfirm={() => applyMutation.mutate()}
            >
              <Button
                type="primary"
                danger
                icon={<RocketOutlined />}
                loading={applyMutation.isPending}
                disabled={!serverReadyToApply}
              >
                Sao lưu & Cập nhật máy chủ
              </Button>
            </Popconfirm>
          </Space>

          <Typography.Paragraph type="secondary" className="!text-[11px] !mb-0">
            Mẹo: Nếu chỉ sửa giao diện hoặc nghiệp vụ máy chủ, sau khi cập nhật máy chủ hoàn tất các
            máy trạm chỉ cần tải lại trang (F5) là tự nhận phiên bản mới.
          </Typography.Paragraph>
        </div>
      </Card>

      <Card
        size="small"
        title={
          <span className="flex items-center gap-2 text-sm font-semibold">
            <CloudDownloadOutlined className="text-[#0070F4]" />
            Cập nhật Máy trạm LAN (ClientSetup.exe)
          </span>
        }
      >
        <div className="space-y-3 text-xs">
          {versionInfo?.isClientInstallerCached ? (
            <Alert
              type="success"
              showIcon
              message={`Đã sẵn sàng bộ cài máy trạm v${versionInfo.cachedClientVersion ?? versionInfo.cachedVersion}`}
              description="Các máy trạm LAN có thể tải trực tiếp từ máy chủ nội bộ (không cần Internet)."
            />
          ) : (
            <Alert
              type="info"
              showIcon
              message="Chưa có bộ cài ClientSetup.exe trong bộ nhớ đệm máy chủ"
              description="Hãy bấm 'Kiểm tra cập nhật' và 'Tải bản cập nhật' (chọn tải kèm ClientSetup.exe) để chia sẻ trong mạng LAN."
            />
          )}

          <div>
            <div className="text-slate-600 font-medium mb-1">
              Đường dẫn tải nội bộ cho máy trạm LAN
            </div>
            <div className="flex items-center gap-2">
              <code className="flex-1 bg-slate-50 border border-slate-200 rounded px-2.5 py-1.5 text-[11px] break-all">
                {clientInstallerUrl}
              </code>
              <Button size="small" icon={<CopyOutlined />} onClick={() => void handleCopyClientUrl()}>
                Copy
              </Button>
            </div>
          </div>

          <Button
            type="default"
            icon={<CloudDownloadOutlined />}
            disabled={!versionInfo?.isClientInstallerCached}
            href={clientInstallerUrl}
            target="_blank"
          >
            Tải ClientSetup.exe từ máy chủ LAN
          </Button>
        </div>
      </Card>
    </div>
  );
}
