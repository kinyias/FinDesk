import { useEffect, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Alert, Button, Card, Checkbox, Popconfirm, Progress, Space, Tag, message } from 'antd';
import {
  CheckCircleOutlined,
  CloudDownloadOutlined,
  RocketOutlined,
  SyncOutlined,
} from '@ant-design/icons';
import { apiEndpoints } from '../../api/endpoints';
import { getApiErrorMessage } from '../../api/httpClient';
import type { UpdateCheckResultDto, UpdateProgressDto } from '../../types/api';

function formatBytes(bytes: number | null | undefined): string {
  if (!bytes || bytes <= 0) return '';
  const mb = bytes / (1024 * 1024);
  return mb >= 1 ? `${mb.toFixed(1)} MB` : `${(bytes / 1024).toFixed(0)} KB`;
}

function compareVersions(left: string, right: string): number {
  const parse = (raw: string) =>
    raw
      .trim()
      .replace(/^v/i, '')
      .split(/[-+]/)[0]
      .split('.')
      .map((part) => Number.parseInt(part, 10) || 0);

  const l = parse(left);
  const r = parse(right);
  const len = Math.max(l.length, r.length);
  for (let i = 0; i < len; i += 1) {
    const diff = (l[i] ?? 0) - (r[i] ?? 0);
    if (diff !== 0) return diff;
  }
  return 0;
}

export function UpdatesTab() {
  const queryClient = useQueryClient();
  const [checkResult, setCheckResult] = useState<UpdateCheckResultDto | null>(null);
  const [includeClient, setIncludeClient] = useState(false);
  const [progress, setProgress] = useState<UpdateProgressDto | null>(null);
  const [restartingState, setRestartingState] = useState<{
    active: boolean;
    targetVersion: string;
    percent: number;
    text: string;
  } | null>(null);

  const pollRef = useRef<number | null>(null);
  const reconnectRef = useRef<number | null>(null);

  const versionQuery = useQuery({
    queryKey: ['app-version'],
    queryFn: apiEndpoints.getAppVersion,
  });

  const stopProgressPolling = () => {
    if (pollRef.current !== null) {
      window.clearInterval(pollRef.current);
      pollRef.current = null;
    }
  };

  const startProgressPolling = () => {
    stopProgressPolling();
    pollRef.current = window.setInterval(async () => {
      try {
        const p = await apiEndpoints.getUpdateProgress();
        setProgress(p);
      } catch {
        // Bỏ qua lỗi tạm thời khi máy chủ đang khởi động lại
      }
    }, 700);
  };

  useEffect(() => {
    return () => {
      stopProgressPolling();
      if (reconnectRef.current !== null) {
        window.clearInterval(reconnectRef.current);
      }
    };
  }, []);

  const startReconnectPolling = (targetVersion: string) => {
    if (reconnectRef.current !== null) {
      window.clearInterval(reconnectRef.current);
    }

    let elapsedSeconds = 0;
    setRestartingState({
      active: true,
      targetVersion,
      percent: 75,
      text: `Đang cài đặt FinDesk v${targetVersion} và khởi động lại máy chủ...`,
    });

    reconnectRef.current = window.setInterval(async () => {
      elapsedSeconds += 3;
      const pct = Math.min(95, 75 + Math.floor(elapsedSeconds / 3));

      try {
        const info = await apiEndpoints.getAppVersion();
        if (elapsedSeconds >= 6) {
          if (reconnectRef.current !== null) {
            window.clearInterval(reconnectRef.current);
            reconnectRef.current = null;
          }
          setRestartingState({
            active: true,
            targetVersion: info.serverVersion,
            percent: 100,
            text: `Máy chủ đã hoạt động trở lại (v${info.serverVersion}). Đang tải lại giao diện...`,
          });
          window.setTimeout(() => window.location.reload(), 1200);
          return;
        }
      } catch {
        // Máy chủ đang dừng để cài đặt — tiếp tục chờ
      }

      setRestartingState({
        active: true,
        targetVersion,
        percent: pct,
        text: `Đang cài đặt và chờ máy chủ khởi động lại (${elapsedSeconds}s)...`,
      });
    }, 3000);
  };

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
    mutationFn: async () => {
      setProgress({
        stage: 'Downloading',
        percent: 1,
        bytesDownloaded: 0,
        totalBytes: checkResult?.server.sizeBytes ?? 0,
        message: 'Đang bắt đầu tải bản cập nhật...',
        updatedAtUtc: new Date().toISOString(),
      });
      startProgressPolling();
      try {
        return await apiEndpoints.downloadUpdate(includeClient);
      } finally {
        stopProgressPolling();
      }
    },
    onSuccess: (res) => {
      setProgress({
        stage: 'Downloaded',
        percent: 100,
        bytesDownloaded: res.serverSizeBytes + (res.clientSizeBytes ?? 0),
        totalBytes: res.serverSizeBytes + (res.clientSizeBytes ?? 0),
        message: res.message,
        updatedAtUtc: new Date().toISOString(),
      });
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
    onError: (err) => {
      setProgress(null);
      message.error(getApiErrorMessage(err, 'Tải bản cập nhật thất bại.'));
    },
  });

  const applyMutation = useMutation({
    mutationFn: async () => {
      setProgress({
        stage: 'BackingUp',
        percent: 25,
        bytesDownloaded: 0,
        totalBytes: 0,
        message: 'Đang sao lưu cơ sở dữ liệu trước khi nâng cấp...',
        updatedAtUtc: new Date().toISOString(),
      });
      startProgressPolling();
      try {
        return await apiEndpoints.applyServerUpdate(false);
      } finally {
        stopProgressPolling();
      }
    },
    onSuccess: (res) => {
      setProgress(null);
      const targetVer =
        checkResult?.latestVersion ?? versionQuery.data?.cachedVersion ?? 'mới';
      message.success(res.message, 6);
      startReconnectPolling(targetVer);
    },
    onError: (err) => {
      setProgress(null);
      message.error(getApiErrorMessage(err, 'Không thể áp dụng bản cập nhật.'));
    },
  });

  const versionInfo = versionQuery.data;
  const isCachedVersionNewer = Boolean(
    versionInfo?.isServerInstallerCached &&
      versionInfo.cachedVersion &&
      versionInfo.serverVersion &&
      compareVersions(versionInfo.cachedVersion, versionInfo.serverVersion) > 0,
  );
  const canApplyUpdate = checkResult
    ? checkResult.hasUpdate && checkResult.isServerCached
    : isCachedVersionNewer;
  const isBusy = downloadMutation.isPending || applyMutation.isPending || Boolean(restartingState?.active);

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
          disabled={isBusy}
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
          {isCachedVersionNewer && (!checkResult || checkResult.hasUpdate) && (
            <Tag color="green" className="m-0">
              Đã tải v{versionInfo?.cachedVersion}
            </Tag>
          )}
        </div>

        {(downloadMutation.isPending || applyMutation.isPending) && progress && (
          <div className="bg-blue-50/70 border border-blue-200 rounded p-3 space-y-1.5">
            <div className="flex items-center justify-between text-xs font-medium text-slate-800">
              <span>{progress.message || 'Đang xử lý...'}</span>
              {progress.totalBytes > 0 && (
                <span className="tabular-nums text-slate-600">
                  {formatBytes(progress.bytesDownloaded)} / {formatBytes(progress.totalBytes)}
                </span>
              )}
            </div>
            <Progress percent={progress.percent} size="small" status="active" />
          </div>
        )}

        {restartingState?.active && (
          <div className="bg-amber-50 border border-amber-200 rounded p-3 space-y-1.5">
            <div className="text-xs font-medium text-amber-900">{restartingState.text}</div>
            <Progress
              percent={restartingState.percent}
              size="small"
              status={restartingState.percent >= 100 ? 'success' : 'active'}
            />
          </div>
        )}

        {checkResult && !checkResult.hasUpdate && !restartingState?.active && (
          <Alert
            type="success"
            showIcon
            icon={<CheckCircleOutlined />}
            message={`Đang ở phiên bản mới nhất (v${checkResult.currentVersion})`}
          />
        )}

        {checkResult && checkResult.hasUpdate && !restartingState?.active && (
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

        {checkResult?.hasUpdate && checkResult.client && !restartingState?.active && (
          <Checkbox
            checked={includeClient}
            disabled={isBusy}
            onChange={(e) => setIncludeClient(e.target.checked)}
          >
            Tải kèm bản cài máy trạm
          </Checkbox>
        )}

        {!restartingState?.active && (
          <Space wrap>
            {checkResult?.hasUpdate && (
              <Button
                icon={<CloudDownloadOutlined />}
                loading={downloadMutation.isPending}
                disabled={applyMutation.isPending}
                onClick={() => downloadMutation.mutate()}
              >
                Tải bản cập nhật
              </Button>
            )}

            <Popconfirm
              title="Sao lưu & Cập nhật máy chủ?"
              description="Hệ thống sẽ tự sao lưu dữ liệu trước khi nâng cấp. Các máy trạm sẽ tạm gián đoạn trong ít phút."
              okText="Cập nhật ngay"
              cancelText="Hủy"
              disabled={!canApplyUpdate || downloadMutation.isPending}
              onConfirm={() => applyMutation.mutate()}
            >
              <Button
                type="primary"
                danger
                icon={<RocketOutlined />}
                loading={applyMutation.isPending}
                disabled={!canApplyUpdate || downloadMutation.isPending}
              >
                Sao lưu & Cập nhật
              </Button>
            </Popconfirm>
          </Space>
        )}
      </div>
    </Card>
  );
}
