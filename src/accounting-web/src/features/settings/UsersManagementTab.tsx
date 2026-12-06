import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Alert,
  Badge,
  Button,
  Card,
  Checkbox,
  Form,
  Input,
  Modal,
  Select,
  Space,
  Switch,
  Tabs,
  Tag,
  Tooltip,
  message,
} from 'antd';
import {
  CheckOutlined,
  CloseOutlined,
  CopyOutlined,
  EditOutlined,
  KeyOutlined,
  LockOutlined,
  PlusOutlined,
  SafetyCertificateOutlined,
} from '@ant-design/icons';
import { apiEndpoints } from '../../api/endpoints';
import { getApiErrorMessage } from '../../api/httpClient';
import { CompactDataTable } from '../../components/layout/CompactDataTable';
import { useAuthStore } from '../../stores/useAuthStore';
import type {
  CreateUserRequest,
  IssueResetCodeResponse,
  PasswordResetRequestDto,
  UpdateUserRequest,
  UserDto,
} from '../../types/api';
import { formatDateTime, formatRoleLabel } from '../../utils/formatters';

function renderResetStatusTag(status: string, expiresAt?: string | null) {
  const isExpired =
    status === 'CodeIssued' && expiresAt ? new Date(expiresAt).getTime() <= Date.now() : false;

  if (isExpired) {
    return <Tag color="default">Mã đã hết hạn</Tag>;
  }

  switch (status) {
    case 'Pending':
      return <Tag color="gold">Chờ duyệt</Tag>;
    case 'CodeIssued':
      return <Tag color="blue">Đã cấp mã</Tag>;
    case 'Completed':
      return <Tag color="green">Đã đặt lại</Tag>;
    case 'Rejected':
      return <Tag color="red">Đã từ chối</Tag>;
    case 'Revoked':
      return <Tag color="default">Đã hủy</Tag>;
    default:
      return <Tag>{status}</Tag>;
  }
}

export function UsersManagementTab() {
  const queryClient = useQueryClient();
  const currentUser = useAuthStore((s) => s.user);
  const isAdmin = currentUser?.role === 'Admin';

  const [includeClosedRequests, setIncludeClosedRequests] = useState(false);

  const [createUserOpen, setCreateUserOpen] = useState(false);
  const [createForm] = Form.useForm<CreateUserRequest>();

  const [editingUser, setEditingUser] = useState<UserDto | null>(null);
  const [editForm] = Form.useForm<UpdateUserRequest>();

  const [resetTargetUser, setResetTargetUser] = useState<{
    id: string;
    username: string;
    fullName: string;
    requestId?: string;
  } | null>(null);
  const [resetTab, setResetTab] = useState<'direct' | 'code'>('direct');
  const [directResetForm] = Form.useForm<{
    newPassword: string;
    confirmPassword: string;
    requireChangeOnNextLogin: boolean;
  }>();

  const [issuedCodeModal, setIssuedCodeModal] = useState<IssueResetCodeResponse | null>(null);
  const [copiedCode, setCopiedCode] = useState(false);

  const [rejectTarget, setRejectTarget] = useState<PasswordResetRequestDto | null>(null);
  const [rejectReason, setRejectReason] = useState('');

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

  const resetRequestsQuery = useQuery({
    queryKey: ['password-reset-requests', includeClosedRequests],
    queryFn: () => apiEndpoints.getPasswordResetRequests(includeClosedRequests),
    enabled: isAdmin,
  });

  const invalidateUserAndResetQueries = () => {
    void queryClient.invalidateQueries({ queryKey: ['users'] });
    void queryClient.invalidateQueries({ queryKey: ['password-reset-requests'] });
  };

  const createUserMutation = useMutation({
    mutationFn: apiEndpoints.createUser,
    onSuccess: () => {
      invalidateUserAndResetQueries();
      setCreateUserOpen(false);
      createForm.resetFields();
      message.success('Đã tạo tài khoản người dùng mới.');
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const updateUserMutation = useMutation({
    mutationFn: ({ id, payload }: { id: string; payload: UpdateUserRequest }) =>
      apiEndpoints.updateUser(id, payload),
    onSuccess: () => {
      invalidateUserAndResetQueries();
      setEditingUser(null);
      message.success('Đã cập nhật thông tin tài khoản.');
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
      invalidateUserAndResetQueries();
      message.success('Đã cập nhật trạng thái tài khoản.');
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const directResetPasswordMutation = useMutation({
    mutationFn: (params: {
      id: string;
      newPassword: string;
      requireChangeOnNextLogin: boolean;
    }) =>
      apiEndpoints.resetUserPassword(
        params.id,
        params.newPassword,
        params.requireChangeOnNextLogin,
      ),
    onSuccess: () => {
      invalidateUserAndResetQueries();
      setResetTargetUser(null);
      directResetForm.resetFields();
      message.success('Đã đặt lại mật khẩu cho người dùng và thu hồi các phiên đăng nhập cũ.');
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const issueCodeMutation = useMutation({
    mutationFn: (params: { userId: string; requestId?: string }) =>
      params.requestId
        ? apiEndpoints.issueResetCodeForRequest(params.requestId, params.userId)
        : apiEndpoints.issueUserResetCode(params.userId),
    onSuccess: (res) => {
      invalidateUserAndResetQueries();
      setResetTargetUser(null);
      setCopiedCode(false);
      setIssuedCodeModal(res);
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const rejectRequestMutation = useMutation({
    mutationFn: (params: { requestId: string; reason?: string }) =>
      apiEndpoints.rejectPasswordResetRequest(params.requestId, params.reason),
    onSuccess: () => {
      invalidateUserAndResetQueries();
      setRejectTarget(null);
      setRejectReason('');
      message.success('Đã từ chối yêu cầu đặt lại mật khẩu.');
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const openResetModalForUser = (
    target: { id: string; username: string; fullName: string; requestId?: string },
    defaultTab: 'direct' | 'code' = 'direct',
  ) => {
    setResetTargetUser(target);
    setResetTab(defaultTab);
    directResetForm.setFieldsValue({
      newPassword: '',
      confirmPassword: '',
      requireChangeOnNextLogin: true,
    });
  };

  const openEditModal = (user: UserDto) => {
    setEditingUser(user);
    editForm.setFieldsValue({
      fullName: user.fullName,
      email: user.email ?? '',
      phone: user.phone ?? '',
      roleId: user.roleId,
      isActive: user.isActive,
    });
  };

  const handleCopyCode = async (code: string) => {
    try {
      await navigator.clipboard.writeText(code);
      setCopiedCode(true);
      message.success('Đã sao chép mã đặt lại mật khẩu.');
    } catch {
      message.warning('Không thể tự động sao chép, vui lòng bôi đen mã để sao chép.');
    }
  };

  const requests = resetRequestsQuery.data ?? [];
  const pendingCount = requests.filter((r) => r.status === 'Pending').length;

  return (
    <div className="space-y-3">
      {(requests.length > 0 || includeClosedRequests) && (
        <Card
          size="small"
          className={pendingCount > 0 ? 'border-amber-300 bg-amber-50/30' : undefined}
          title={
            <div className="flex items-center gap-2 text-sm font-semibold">
              <SafetyCertificateOutlined className="text-amber-600" />
              <span>Yêu cầu đặt lại mật khẩu từ người dùng</span>
              {pendingCount > 0 && (
                <Badge count={pendingCount} color="#d97706" />
              )}
            </div>
          }
          extra={
            <Space size={8}>
              <span className="text-xs text-slate-500">Hiện lịch sử đã xử lý</span>
              <Switch
                size="small"
                checked={includeClosedRequests}
                onChange={setIncludeClosedRequests}
              />
            </Space>
          }
        >
          <CompactDataTable<PasswordResetRequestDto>
            rowKey="id"
            loading={resetRequestsQuery.isLoading}
            dataSource={requests}
            pagination={false}
            columns={[
              {
                title: 'Tài khoản',
                key: 'username',
                render: (_, record) => (
                  <div>
                    <div className="font-semibold text-slate-900">{record.username}</div>
                    <div className="text-[11px] text-slate-500">
                      {record.fullName} · {formatRoleLabel(record.roleName)}
                    </div>
                  </div>
                ),
              },
              {
                title: 'Trạng thái',
                dataIndex: 'status',
                key: 'status',
                render: (status: string, record) => renderResetStatusTag(status, record.expiresAt),
              },
              {
                title: 'Ghi chú / Máy gửi',
                key: 'note',
                render: (_, record) => (
                  <div className="text-xs">
                    <div className="text-slate-700">{record.requestNote || '—'}</div>
                    <div className="text-[11px] text-slate-400">
                      {[record.requestedByMachine, record.requestedByIp].filter(Boolean).join(' · ') || '—'}
                    </div>
                  </div>
                ),
              },
              {
                title: 'Thời gian gửi',
                dataIndex: 'requestedAt',
                key: 'requestedAt',
                render: (val: string) => (
                  <span className="tabular-nums text-xs text-slate-500">
                    {formatDateTime(val)}
                  </span>
                ),
              },
              {
                title: 'Hạn mã',
                key: 'expiresAt',
                render: (_, record) =>
                  record.expiresAt ? (
                    <span className="tabular-nums text-xs text-slate-500">
                      {formatDateTime(record.expiresAt)}
                    </span>
                  ) : (
                    <span className="text-xs text-slate-400">—</span>
                  ),
              },
              {
                title: 'Xử lý',
                key: 'actions',
                align: 'right',
                render: (_, record) => {
                  const isOpen = record.status === 'Pending' || record.status === 'CodeIssued';
                  if (!isOpen) {
                    return (
                      <span className="text-[11px] text-slate-400">
                        {record.rejectionReason || (record.completedAt ? formatDateTime(record.completedAt) : 'Đã đóng')}
                      </span>
                    );
                  }
                  return (
                    <Space size={4}>
                      <Button
                        size="small"
                        type="primary"
                        icon={<KeyOutlined />}
                        loading={issueCodeMutation.isPending}
                        onClick={() =>
                          issueCodeMutation.mutate({
                            userId: record.userId,
                            requestId: record.id,
                          })
                        }
                      >
                        Cấp mã 1 lần
                      </Button>
                      <Button
                        size="small"
                        onClick={() =>
                          openResetModalForUser(
                            {
                              id: record.userId,
                              username: record.username,
                              fullName: record.fullName,
                              requestId: record.id,
                            },
                            'direct',
                          )
                        }
                      >
                        Đặt MK trực tiếp
                      </Button>
                      <Button
                        size="small"
                        danger
                        icon={<CloseOutlined />}
                        onClick={() => {
                          setRejectTarget(record);
                          setRejectReason('');
                        }}
                      >
                        Từ chối
                      </Button>
                    </Space>
                  );
                },
              },
            ]}
          />
        </Card>
      )}

      <div className="flex justify-between items-center bg-white border border-slate-200 rounded-md px-3.5 py-2.5">
        <div className="text-xs text-slate-600">
          Quản lý người dùng nội bộ, phân quyền xem giá vốn / lợi nhuận và đặt lại mật khẩu.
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
            render: (val: string, record) => (
              <div className="flex items-center gap-1.5 flex-wrap">
                <span className="font-semibold text-slate-900">{val}</span>
                {record.mustChangePassword && (
                  <Tag color="orange" className="m-0 text-[10px]">
                    Chờ đổi MK
                  </Tag>
                )}
              </div>
            ),
          },
          { title: 'Họ tên', dataIndex: 'fullName', key: 'fullName' },
          {
            title: 'Vai trò',
            dataIndex: 'roleName',
            key: 'roleName',
            render: (role: string, record) => (
              <Tag color={record.canViewCostAndProfit ? 'blue' : 'default'}>
                {formatRoleLabel(role)}
              </Tag>
            ),
          },
          {
            title: 'Xem giá vốn',
            dataIndex: 'canViewCostAndProfit',
            key: 'canViewCostAndProfit',
            render: (allowed: boolean) =>
              allowed ? (
                <Tag color="green">Cho phép</Tag>
              ) : (
                <Tag color="orange">Ẩn giá vốn</Tag>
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
          {
            title: 'Thao tác',
            key: 'actions',
            align: 'right',
            render: (_, record) => (
              <Space size={4}>
                <Tooltip title="Đặt lại mật khẩu hoặc cấp mã đặt lại">
                  <Button
                    size="small"
                    icon={<KeyOutlined />}
                    onClick={() =>
                      openResetModalForUser(
                        {
                          id: record.id,
                          username: record.username,
                          fullName: record.fullName,
                        },
                        'direct',
                      )
                    }
                  >
                    Đặt lại MK
                  </Button>
                </Tooltip>
                <Tooltip title="Chỉnh sửa thông tin & vai trò">
                  <Button
                    size="small"
                    icon={<EditOutlined />}
                    onClick={() => openEditModal(record)}
                  />
                </Tooltip>
              </Space>
            ),
          },
        ]}
      />

      {/* Modal tạo tài khoản */}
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
            rules={[
              { required: true, message: 'Nhập tên đăng nhập' },
              { min: 3, message: 'Tên đăng nhập tối thiểu 3 ký tự' },
            ]}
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
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
            <Form.Item name="phone" label="Số điện thoại">
              <Input placeholder="VD: 0901234567" />
            </Form.Item>
            <Form.Item
              name="email"
              label="Email"
              rules={[{ type: 'email', message: 'Email không hợp lệ' }]}
            >
              <Input placeholder="VD: nhanvien@congty.vn" />
            </Form.Item>
          </div>
          <Form.Item
            name="password"
            label="Mật khẩu"
            rules={[
              { required: true, message: 'Nhập mật khẩu' },
              { min: 6, message: 'Mật khẩu tối thiểu 6 ký tự' },
            ]}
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
                label: `${formatRoleLabel(r.name)} — ${r.canViewCostAndProfit ? 'Xem được giá vốn' : 'Ẩn giá vốn / lợi nhuận'}`,
              }))}
            />
          </Form.Item>
        </Form>
      </Modal>

      {/* Modal chỉnh sửa người dùng */}
      <Modal
        title={editingUser ? `Chỉnh sửa tài khoản: ${editingUser.username}` : 'Chỉnh sửa tài khoản'}
        open={Boolean(editingUser)}
        onCancel={() => setEditingUser(null)}
        onOk={() => editForm.submit()}
        confirmLoading={updateUserMutation.isPending}
        okText="Lưu thay đổi"
        cancelText="Hủy"
      >
        <Form
          form={editForm}
          layout="vertical"
          onFinish={(vals) => {
            if (!editingUser) return;
            updateUserMutation.mutate({
              id: editingUser.id,
              payload: {
                fullName: vals.fullName,
                email: vals.email || null,
                phone: vals.phone || null,
                roleId: vals.roleId,
                isActive: vals.isActive,
              },
            });
          }}
        >
          <Form.Item
            name="fullName"
            label="Họ tên"
            rules={[{ required: true, message: 'Nhập họ tên' }]}
          >
            <Input />
          </Form.Item>
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
            <Form.Item name="phone" label="Số điện thoại">
              <Input />
            </Form.Item>
            <Form.Item
              name="email"
              label="Email"
              rules={[{ type: 'email', message: 'Email không hợp lệ' }]}
            >
              <Input />
            </Form.Item>
          </div>
          <Form.Item
            name="roleId"
            label="Vai trò"
            rules={[{ required: true, message: 'Chọn vai trò' }]}
          >
            <Select
              options={(rolesQuery.data ?? []).map((r) => ({
                value: r.id,
                label: `${formatRoleLabel(r.name)} — ${r.canViewCostAndProfit ? 'Xem được giá vốn' : 'Ẩn giá vốn / lợi nhuận'}`,
              }))}
            />
          </Form.Item>
          <Form.Item name="isActive" label="Trạng thái hoạt động" valuePropName="checked">
            <Switch disabled={editingUser?.id === currentUser?.id} />
          </Form.Item>
        </Form>
      </Modal>

      {/* Modal đặt lại mật khẩu cho người dùng */}
      <Modal
        title={
          <span className="flex items-center gap-2">
            <KeyOutlined className="text-[#0070F4]" />
            Đặt lại mật khẩu: {resetTargetUser?.username} ({resetTargetUser?.fullName})
          </span>
        }
        open={Boolean(resetTargetUser)}
        onCancel={() => setResetTargetUser(null)}
        footer={null}
        destroyOnClose
      >
        <Tabs
          activeKey={resetTab}
          onChange={(k) => setResetTab(k as 'direct' | 'code')}
          items={[
            {
              key: 'direct',
              label: 'Đặt mật khẩu trực tiếp',
              children: (
                <Form
                  form={directResetForm}
                  layout="vertical"
                  initialValues={{ requireChangeOnNextLogin: true }}
                  onFinish={(vals) => {
                    if (!resetTargetUser) return;
                    directResetPasswordMutation.mutate({
                      id: resetTargetUser.id,
                      newPassword: vals.newPassword,
                      requireChangeOnNextLogin: vals.requireChangeOnNextLogin,
                    });
                  }}
                >
                  <Alert
                    type="info"
                    showIcon
                    className="mb-3 text-xs"
                    message="Mọi phiên đăng nhập hiện tại của tài khoản này sẽ tự động bị đăng xuất."
                  />
                  <Form.Item
                    name="newPassword"
                    label="Mật khẩu mới"
                    rules={[
                      { required: true, message: 'Vui lòng nhập mật khẩu mới' },
                      { min: 6, message: 'Mật khẩu mới tối thiểu 6 ký tự' },
                    ]}
                  >
                    <Input.Password
                      prefix={<LockOutlined className="text-slate-400" />}
                      placeholder="Tối thiểu 6 ký tự"
                      autoComplete="new-password"
                    />
                  </Form.Item>
                  <Form.Item
                    name="confirmPassword"
                    label="Xác nhận mật khẩu mới"
                    dependencies={['newPassword']}
                    rules={[
                      { required: true, message: 'Vui lòng xác nhận mật khẩu mới' },
                      ({ getFieldValue }) => ({
                        validator(_, value) {
                          if (!value || getFieldValue('newPassword') === value) {
                            return Promise.resolve();
                          }
                          return Promise.reject(new Error('Mật khẩu xác nhận không khớp'));
                        },
                      }),
                    ]}
                  >
                    <Input.Password
                      prefix={<LockOutlined className="text-slate-400" />}
                      placeholder="Nhập lại mật khẩu mới"
                      autoComplete="new-password"
                    />
                  </Form.Item>
                  <Form.Item name="requireChangeOnNextLogin" valuePropName="checked">
                    <Checkbox>
                      Yêu cầu người dùng tự đổi mật khẩu riêng ở lần đăng nhập tiếp theo
                    </Checkbox>
                  </Form.Item>
                  <div className="flex justify-end gap-2">
                    <Button onClick={() => setResetTargetUser(null)}>Hủy</Button>
                    <Button
                      type="primary"
                      htmlType="submit"
                      loading={directResetPasswordMutation.isPending}
                    >
                      Xác nhận đặt lại mật khẩu
                    </Button>
                  </div>
                </Form>
              ),
            },
            {
              key: 'code',
              label: 'Cấp mã đặt lại 1 lần (15 phút)',
              children: (
                <div className="space-y-3 py-1">
                  <p className="text-xs text-slate-600 m-0">
                    Hệ thống sẽ tạo một mã khôi phục gồm 8 ký tự có hiệu lực trong{' '}
                    <strong>15 phút</strong> (dùng tối đa 1 lần, khóa sau 5 lần nhập sai). Nhân viên
                    dùng mã này tại mục <strong>Quên mật khẩu? → Đã có mã đặt lại</strong> trên màn
                    hình đăng nhập để tự đặt mật khẩu riêng.
                  </p>
                  <div className="flex justify-end gap-2 pt-2">
                    <Button onClick={() => setResetTargetUser(null)}>Hủy</Button>
                    <Button
                      type="primary"
                      icon={<KeyOutlined />}
                      loading={issueCodeMutation.isPending}
                      onClick={() => {
                        if (!resetTargetUser) return;
                        issueCodeMutation.mutate({
                          userId: resetTargetUser.id,
                          requestId: resetTargetUser.requestId,
                        });
                      }}
                    >
                      Tạo mã đặt lại ngay
                    </Button>
                  </div>
                </div>
              ),
            },
          ]}
        />
      </Modal>

      {/* Modal hiển thị mã đặt lại vừa cấp */}
      <Modal
        title={
          <span className="flex items-center gap-2">
            <SafetyCertificateOutlined className="text-emerald-600" />
            Mã đặt lại mật khẩu một lần
          </span>
        }
        open={Boolean(issuedCodeModal)}
        onCancel={() => setIssuedCodeModal(null)}
        footer={[
          <Button key="close" type="primary" onClick={() => setIssuedCodeModal(null)}>
            Đã ghi nhận
          </Button>,
        ]}
      >
        {issuedCodeModal && (
          <div className="space-y-3 py-1">
            <div className="text-xs text-slate-600">
              Cấp cho tài khoản: <strong>{issuedCodeModal.username}</strong> ({issuedCodeModal.fullName})
            </div>

            <div className="p-4 rounded-md border border-blue-200 bg-blue-50 flex items-center justify-between gap-3">
              <div>
                <div className="text-[11px] text-slate-500">Mã đặt lại (chỉ hiển thị 1 lần)</div>
                <div className="text-2xl font-bold font-mono tracking-widest text-[#0052CC] select-all">
                  {issuedCodeModal.resetCode}
                </div>
              </div>
              <Button
                icon={copiedCode ? <CheckOutlined /> : <CopyOutlined />}
                onClick={() => void handleCopyCode(issuedCodeModal.resetCode)}
              >
                {copiedCode ? 'Đã chép' : 'Sao chép'}
              </Button>
            </div>

            <Alert
              type="warning"
              showIcon
              className="text-xs"
              message={`Mã có hiệu lực đến ${formatDateTime(issuedCodeModal.expiresAt)}`}
              description="Vì lý do bảo mật, mã này không được lưu dạng văn bản thuần và sẽ không thể xem lại sau khi đóng hộp thoại."
            />
          </div>
        )}
      </Modal>

      {/* Modal từ chối yêu cầu */}
      <Modal
        title="Từ chối yêu cầu đặt lại mật khẩu"
        open={Boolean(rejectTarget)}
        onCancel={() => setRejectTarget(null)}
        onOk={() => {
          if (!rejectTarget) return;
          rejectRequestMutation.mutate({
            requestId: rejectTarget.id,
            reason: rejectReason.trim() || undefined,
          });
        }}
        confirmLoading={rejectRequestMutation.isPending}
        okText="Xác nhận từ chối"
        okButtonProps={{ danger: true }}
        cancelText="Hủy"
      >
        <div className="space-y-2 py-1">
          <div className="text-xs text-slate-600">
            Tài khoản: <strong>{rejectTarget?.username}</strong> ({rejectTarget?.fullName})
          </div>
          <Input.TextArea
            rows={2}
            maxLength={300}
            value={rejectReason}
            onChange={(e) => setRejectReason(e.target.value)}
            placeholder="Lý do từ chối (tùy chọn)..."
          />
        </div>
      </Modal>
    </div>
  );
}
