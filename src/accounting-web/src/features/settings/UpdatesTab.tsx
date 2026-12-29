import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Alert, Button, Card, Checkbox, Popconfirm, Space, Tag, message } from 'antd';
import {
  CheckCircleOutlined,
  CloudDownloadOutlined,
  RocketOutlined,
  SyncOutlined,
} from '@ant-design/icons';
import { apiEndpoints } from '../../api/endpoints';
import { getApiErrorMessage } from '../../api/httpClient';
import type { UpdateCheckResultDto } from '../../types/api';

function formatBytes(bytes: number | null | undefined): string {
  if (!bytes || bytes <= 0) return '';
  const mb = bytes / (1024 * 1024);
  return mb >= 1 ? `${mb.toFixed(1)} MB` : `${(bytes / 1024).toFixed(0)} KB`;
}

export function UpdatesTab() {
  const queryClient = useQueryClient();
  const [checkResult, setCheckResult] = useState<UpdateCheckResultDto | null>(null);
  const [includeClient, setIncludeClient] = useState(false);

  const versionQuery = useQuery({
    queryKey: ['app-version'],
    queryFn: apiEndpoints.getAppVersion,
  });

  const checkMutation = useMutation({
    mutationFn: apiEndpoints.checkForUpdates,
    onSuccess: (data) => {
      setCheckResult(data);
      if (data.hasUpdate) {
        message.info(`Đã có phiên bản mới: v${data.latestVersion}`);
      } else {
        message.success(`Bạn đang dùng phiên bản mới nhất (v${data.currentVersion}).`);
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
  const serverReadyToApply =
    Boolean(versionInfo?.isServerInstallerCached) || Boolean(checkResult?.isServerCached);

  return (
    <Card
      size="small"
      className="max-w-xl"
      title={
        <span className="flex items-center gap-2 text-sm font-semibold">
          <SyncOutlined className="text-[#0070F4]" />
          Cập nhật phần mềm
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
        <div className="flex items-center justify-between bg-slate-50 border border-slate-200 rounded px-3 py-2.5">
          <div>
            <div className="text-slate-500">Phiên bản hiện tại</div>
            <div className="font-semibold text-slate-900 text-sm mt-0.5">
              v{versionInfo?.serverVersion ?? '—'}
            </div>
          </div>
          {versionInfo?.isServerInstallerCached && (
            <Tag color="green" className="m-0">
              Đã tải v{versionInfo.cachedVersion}
            </Tag>
          )}
        </div>

        {checkResult && !checkResult.hasUpdate && (
          <Alert
            type="success"
            showIcon
            icon={<CheckCircleOutlined />}
            message={`Đang ở phiên bản mới nhất (v${checkResult.currentVersion})`}
          />
        )}

        {checkResult && checkResult.hasUpdate && (
          <Alert
            type="info"
            showIcon
            message={
              <span className="font-semibold">
                Có phiên bản mới: v{checkResult.latestVersion}
                {checkResult.server.sizeBytes
                  ? ` (${formatBytes(checkResult.server.sizeBytes)})`
                  : ''}
              </span>
            }
            description={
              checkResult.releaseNotes ? (
                <div className="whitespace-pre-line text-xs text-slate-700 mt-1">
                  {checkResult.releaseNotes}
                </div>
              ) : undefined
            }
          />
        )}

        {checkResult?.hasUpdate && checkResult.client && (
          <Checkbox
            checked={includeClient}
            onChange={(e) => setIncludeClient(e.target.checked)}
          >
            Tải kèm bản cài máy trạm
          </Checkbox>
        )}

        <Space wrap>
          {checkResult?.hasUpdate && (
            <Button
              icon={<CloudDownloadOutlined />}
              loading={downloadMutation.isPending}
              onClick={() => downloadMutation.mutate()}
            >
              Tải bản cập nhật
            </Button>
          )}

          {serverReadyToApply && (
            <Popconfirm
              title="Sao lưu & Cập nhật máy chủ?"
              description="Hệ thống sẽ tự sao lưu dữ liệu trước khi nâng cấp. Các máy trạm sẽ tạm gián đoạn trong ít phút."
              okText="Cập nhật ngay"
              cancelText="Hủy"
              onConfirm={() => applyMutation.mutate()}
            >
              <Button
                type="primary"
                danger
                icon={<RocketOutlined />}
                loading={applyMutation.isPending}
              >
                Sao lưu & Cập nhật
              </Button>
            </Popconfirm>
          )}
        </Space>
      </div>
    </Card>
  );
}
