import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Alert,
  Button,
  Card,
  Form,
  Input,
  Modal,
  Select,
  Switch,
  Tabs,
  Tag,
  message,
} from 'antd';
import {
  CheckCircleOutlined,
  DesktopOutlined,
  KeyOutlined,
  PlusOutlined,
  PrinterOutlined,
  UserOutlined,
} from '@ant-design/icons';
import { apiEndpoints } from '../../api/endpoints';
import { getApiErrorMessage } from '../../api/httpClient';
import { lanSignalRClient } from '../../api/signalrClient';
import { desktopBridge } from '../../bridge/desktopBridge';
import { CompactDataTable } from '../../components/layout/CompactDataTable';
import { useAppConfigStore } from '../../stores/useAppConfigStore';
import { useAuthStore } from '../../stores/useAuthStore';
import type { CreateUserRequest, SystemSettingDto, UserDto } from '../../types/api';
import { formatDateTime } from '../../utils/formatters';

export function SettingsPage() {
  const queryClient = useQueryClient();
  const currentUser = useAuthStore((s) => s.user);
  const isAdmin = currentUser?.role === 'Admin';

  const mode = useAppConfigStore((s) => s.mode);
  const serverUrl = useAppConfigStore((s) => s.serverUrl);
  const machineName = useAppConfigStore((s) => s.machineName);
  const isDesktopShell = useAppConfigStore((s) => s.isDesktopShell);
  const printers = useAppConfigStore((s) => s.printers);
  const defaultPrinter = useAppConfigStore((s) => s.defaultPrinter);
  const setServerUrl = useAppConfigStore((s) => s.setServerUrl);
  const refreshPrinters = useAppConfigStore((s) => s.refreshPrinters);

  const [draftUrl, setDraftUrl] = useState(serverUrl);
  const [testingUrl, setTestingUrl] = useState(false);
  const [urlTestResult, setUrlTestResult] = useState<{ ok: boolean; text: string } | null>(null);

  const [createUserOpen, setCreateUserOpen] = useState(false);
  const [createForm] = Form.useForm<CreateUserRequest>();

  const usersQuery = useQuery({
    queryKey: ['users'],
    queryFn: apiEndpoints.getUsers,
    enabled: isAdmin,
  });

  const rolesQuery = useQuery({
    queryKey: ['roles'],
    queryFn: apiEndpoints.getRoles,
    enabled: isAdmin,
  });

  const settingsQuery = useQuery({
    queryKey: ['system-settings'],
    queryFn: apiEndpoints.getSystemSettings,
  });

  const createUserMutation = useMutation({
    mutationFn: apiEndpoints.createUser,
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['users'] });
      setCreateUserOpen(false);
      createForm.resetFields();
      message.success('Đã tạo tài khoản người dùng mới.');
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const toggleUserActiveMutation = useMutation({
    mutationFn: (user: UserDto) =>
      apiEndpoints.updateUser(user.id, {
        fullName: user.fullName,
        email: user.email,
        phone: user.phone,
        roleId: user.roleId,
        isActive: !user.isActive,
      }),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['users'] });
      message.success('Đã cập nhật trạng thái tài khoản.');
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const upsertSettingMutation = useMutation({
    mutationFn: (params: { key: string; value: string; dataType?: string; description?: string }) =>
      apiEndpoints.upsertSystemSetting(params.key, {
        value: params.value,
        dataType: params.dataType,
        description: params.description,
      }),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['system-settings'] });
      message.success('Đã lưu thiết lập hệ thống.');
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const handleTestUrl = async () => {
    setTestingUrl(true);
    const res = await desktopBridge.testServerConnection(draftUrl);
    setUrlTestResult({ ok: res.isHealthy, text: res.message });
    setTestingUrl(false);
  };

  const handleSaveUrl = async () => {
    await setServerUrl(draftUrl);
    await lanSignalRClient.start();
    message.success('Đã cập nhật địa chỉ Máy chủ LAN.');
  };

  const lanTabContent = (
    <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
      <Card
        size="small"
        title={
          <span className="flex items-center gap-2 text-sm font-semibold">
            <DesktopOutlined className="text-[#0070F4]" />
            Cấu hình Máy trạm & Kết nối LAN
          </span>
        }
      >
        <div className="space-y-3">
          <div className="grid grid-cols-2 gap-2 text-xs bg-slate-50 border border-slate-200 rounded p-3">
            <div>
              <div className="text-slate-500">Môi trường chạy</div>
              <div className="font-semibold text-slate-900 mt-0.5">
                {isDesktopShell ? 'WPF WebView2 DesktopShell' : 'Trình duyệt Web LAN'}
              </div>
            </div>
            <div>
              <div className="text-slate-500">Chế độ</div>
              <div className="font-semibold text-slate-900 mt-0.5">{mode}</div>
            </div>
            <div>
              <div className="text-slate-500">Tên máy trạm (MachineName)</div>
              <div className="font-semibold text-slate-900 mt-0.5">{machineName}</div>
            </div>
            <div>
              <div className="text-slate-500">API đang kết nối</div>
              <div className="font-semibold text-[#0070F4] mt-0.5 break-all">{serverUrl}</div>
            </div>
          </div>

          <div>
            <label className="block text-xs font-medium text-slate-700 mb-1">
              Địa chỉ Máy chủ FinDesk API
            </label>
            <Input
              value={draftUrl}
              onChange={(e) => setDraftUrl(e.target.value)}
              placeholder="http://192.168.1.100:5000"
            />
          </div>

          {urlTestResult && (
            <Alert
              type={urlTestResult.ok ? 'success' : 'error'}
              icon={urlTestResult.ok ? <CheckCircleOutlined /> : undefined}
              showIcon
              message={urlTestResult.text}
            />
          )}

          <div className="flex flex-wrap gap-2">
            <Button loading={testingUrl} onClick={() => void handleTestUrl()}>
              Kiểm tra kết nối
            </Button>
            <Button type="primary" onClick={() => void handleSaveUrl()}>
              Lưu & Kết nối lại
            </Button>
            {isDesktopShell && (
              <Button onClick={() => void desktopBridge.openLanConfig()}>
                Mở hộp thoại WPF LAN Config
              </Button>
            )}
          </div>
        </div>
      </Card>

      <Card
        size="small"
        title={
          <span className="flex items-center gap-2 text-sm font-semibold">
            <PrinterOutlined className="text-[#0070F4]" />
            Máy in Cục bộ (qua C# HostBridge)
          </span>
        }
        extra={
          <Button size="small" onClick={() => void refreshPrinters()}>
            Làm mới
          </Button>
        }
      >
        {!isDesktopShell ? (
          <Alert
            type="info"
            showIcon
            message="Đang mở bằng trình duyệt web"
            description="Để liệt kê danh sách máy in Windows và in im lặng (Silent Print), hãy mở ứng dụng bằng Accounting.DesktopShell.exe."
          />
        ) : printers.length === 0 ? (
          <div className="text-xs text-slate-500">Không phát hiện máy in Windows nào.</div>
        ) : (
          <div className="space-y-1.5">
            {printers.map((printer) => (
              <div
                key={printer}
                className="flex items-center justify-between px-2.5 py-1.5 bg-slate-50 border border-slate-200 rounded text-xs"
              >
                <span className="font-medium text-slate-800">{printer}</span>
                {printer === defaultPrinter && (
                  <Tag color="blue" className="m-0">
                    Mặc định
                  </Tag>
                )}
              </div>
            ))}
          </div>
        )}
      </Card>
    </div>
  );

  const usersTabContent = (
    <div className="space-y-3">
      <div className="flex justify-between items-center bg-white border border-slate-200 rounded-md px-3.5 py-2.5">
        <div className="text-xs text-slate-600">
          Quản lý người dùng nội bộ & phân quyền xem giá vốn / lợi nhuận (Admin, Accountant, SalesStaff).
        </div>
        <Button
          type="primary"
          icon={<PlusOutlined />}
          onClick={() => setCreateUserOpen(true)}
        >
          Tạo tài khoản
        </Button>
      </div>

      <CompactDataTable<UserDto>
        rowKey="id"
        loading={usersQuery.isLoading}
        dataSource={usersQuery.data ?? []}
        columns={[
          {
            title: 'Tên đăng nhập',
            dataIndex: 'username',
            key: 'username',
            render: (val: string) => <span className="font-semibold text-slate-900">{val}</span>,
          },
          { title: 'Họ tên', dataIndex: 'fullName', key: 'fullName' },
          {
            title: 'Vai trò',
            dataIndex: 'roleName',
            key: 'roleName',
            render: (role: string, record) => (
              <Tag color={record.canViewCostAndProfit ? 'blue' : 'default'}>
                {role}
              </Tag>
            ),
          },
          {
            title: 'Xem giá vốn',
            dataIndex: 'canViewCostAndProfit',
            key: 'canViewCostAndProfit',
            render: (allowed: boolean) =>
              allowed ? (
                <Tag color="green">Có</Tag>
              ) : (
                <Tag color="red">Bị chặn từ API</Tag>
              ),
          },
          {
            title: 'Đăng nhập gần nhất',
            dataIndex: 'lastLoginAt',
            key: 'lastLoginAt',
            render: (val: string | null) => (
              <span className="tabular-nums text-xs text-slate-500">
                {formatDateTime(val)}
              </span>
            ),
          },
          {
            title: 'Hoạt động',
            key: 'isActive',
            render: (_, record) => (
              <Switch
                size="small"
                checked={record.isActive}
                disabled={record.id === currentUser?.id}
                onChange={() => toggleUserActiveMutation.mutate(record)}
              />
            ),
          },
        ]}
      />

      <Modal
        title="Tạo tài khoản nhân viên mới"
        open={createUserOpen}
        onCancel={() => setCreateUserOpen(false)}
        onOk={() => createForm.submit()}
        confirmLoading={createUserMutation.isPending}
        okText="Tạo tài khoản"
        cancelText="Hủy"
      >
        <Form
          form={createForm}
          layout="vertical"
          onFinish={(vals) => createUserMutation.mutate({ ...vals, isActive: true })}
        >
          <Form.Item
            name="username"
            label="Tên đăng nhập"
            rules={[{ required: true, message: 'Nhập tên đăng nhập' }]}
          >
            <Input placeholder="VD: banhang01" />
          </Form.Item>
          <Form.Item
            name="fullName"
            label="Họ tên"
            rules={[{ required: true, message: 'Nhập họ tên' }]}
          >
            <Input placeholder="VD: Nguyễn Văn A" />
          </Form.Item>
          <Form.Item
            name="password"
            label="Mật khẩu"
            rules={[{ required: true, min: 6, message: 'Mật khẩu tối thiểu 6 ký tự' }]}
          >
            <Input.Password />
          </Form.Item>
          <Form.Item
            name="roleId"
            label="Vai trò"
            rules={[{ required: true, message: 'Chọn vai trò' }]}
          >
            <Select
              placeholder="Chọn vai trò"
              options={(rolesQuery.data ?? []).map((r) => ({
                value: r.id,
                label: `${r.name} — ${r.canViewCostAndProfit ? 'Xem được giá vốn' : 'Ẩn giá vốn/lợi nhuận'}`,
              }))}
            />
          </Form.Item>
        </Form>
      </Modal>
    </div>
  );

  const settingsTabContent = (
    <CompactDataTable<SystemSettingDto>
      rowKey="id"
      loading={settingsQuery.isLoading}
      dataSource={settingsQuery.data ?? []}
      pagination={false}
      columns={[
        {
          title: 'Khóa thiết lập',
          dataIndex: 'key',
          key: 'key',
          render: (key: string) => <code className="text-xs font-semibold">{key}</code>,
        },
        {
          title: 'Mô tả',
          dataIndex: 'description',
          key: 'description',
        },
        {
          title: 'Giá trị hiện tại',
          dataIndex: 'value',
          key: 'value',
          render: (val: string, record) => {
            if (record.dataType === 'bool') {
              return (
                <Switch
                  size="small"
                  checked={val === 'true'}
                  disabled={!isAdmin}
                  onChange={(checked) =>
                    upsertSettingMutation.mutate({
                      key: record.key,
                      value: checked ? 'true' : 'false',
                      dataType: 'bool',
                    })
                  }
                />
              );
            }
            return <span className="font-medium text-slate-900">{val || '—'}</span>;
          },
        },
        {
          title: 'Cập nhật lúc',
          dataIndex: 'updatedAt',
          key: 'updatedAt',
          render: (iso: string) => (
            <span className="tabular-nums text-xs text-slate-500">{formatDateTime(iso)}</span>
          ),
        },
      ]}
    />
  );

  return (
    <div className="space-y-3">
      <div>
        <h1 className="text-lg font-semibold text-slate-900 m-0">Thiết lập Hệ thống</h1>
        <p className="text-xs text-slate-500 m-0 mt-0.5">
          Cấu hình kết nối mạng LAN, máy in cục bộ và phân quyền nhân viên.
        </p>
      </div>

      <Tabs
        defaultActiveKey="lan"
        items={[
          {
            key: 'lan',
            label: (
              <span className="flex items-center gap-1.5">
                <DesktopOutlined /> Kết nối LAN & Máy in
              </span>
            ),
            children: lanTabContent,
          },
          ...(isAdmin
            ? [
                {
                  key: 'users',
                  label: (
                    <span className="flex items-center gap-1.5">
                      <UserOutlined /> Tài khoản & Phân quyền
                    </span>
                  ),
                  children: usersTabContent,
                },
              ]
            : []),
          {
            key: 'system',
            label: (
              <span className="flex items-center gap-1.5">
                <KeyOutlined /> Tham số Nghiệp vụ
              </span>
            ),
            children: settingsTabContent,
          },
        ]}
      />
    </div>
  );
}
