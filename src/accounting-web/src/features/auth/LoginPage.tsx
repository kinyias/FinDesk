import { useState } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { Alert, Button, Form, Input, Modal, Tabs, Tag } from 'antd';
import {
  CheckCircleOutlined,
  DesktopOutlined,
  KeyOutlined,
  LockOutlined,
  SendOutlined,
  UserOutlined,
} from '@ant-design/icons';
import { apiEndpoints } from '../../api/endpoints';
import { getApiErrorMessage } from '../../api/httpClient';
import { desktopBridge } from '../../bridge/desktopBridge';
import { useAppConfigStore } from '../../stores/useAppConfigStore';
import { useAuthStore } from '../../stores/useAuthStore';
import { formatServerDisplayLabel } from '../../utils/formatters';

export function LoginPage() {
  const navigate = useNavigate();
  const location = useLocation();
  const setAuth = useAuthStore((s) => s.setAuth);
  const versionQuery = useQuery({
    queryKey: ['app-version'],
    queryFn: apiEndpoints.getAppVersion,
    retry: false,
    staleTime: 5 * 60 * 1000,
  });

  const serverUrl = useAppConfigStore((s) => s.serverUrl);
  const mode = useAppConfigStore((s) => s.mode);
  const machineName = useAppConfigStore((s) => s.machineName);
  const isDesktopShell = useAppConfigStore((s) => s.isDesktopShell);
  const setServerUrl = useAppConfigStore((s) => s.setServerUrl);

  const [loginForm] = Form.useForm<{ username: string; password: string }>();
  const [submitting, setSubmitting] = useState(false);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);
  const [successMsg, setSuccessMsg] = useState<string | null>(null);

  const [forgotModalOpen, setForgotModalOpen] = useState(false);
  const [forgotTab, setForgotTab] = useState<'request' | 'code'>('request');
  const [requestForm] = Form.useForm<{ username: string; note?: string }>();
  const [codeForm] = Form.useForm<{
    username: string;
    resetCode: string;
    newPassword: string;
    confirmPassword: string;
  }>();
  const [requestSubmitting, setRequestSubmitting] = useState(false);
  const [requestFeedback, setRequestFeedback] = useState<string | null>(null);
  const [requestError, setRequestError] = useState<string | null>(null);
  const [resetSubmitting, setResetSubmitting] = useState(false);
  const [resetError, setResetError] = useState<string | null>(null);

  const [lanModalOpen, setLanModalOpen] = useState(false);
  const [draftServerUrl, setDraftServerUrl] = useState(serverUrl);
  const [testingLan, setTestingLan] = useState(false);
  const [lanTestFeedback, setLanTestFeedback] = useState<{
    ok: boolean;
    text: string;
  } | null>(null);

  const fromPath = (location.state as { from?: { pathname?: string } } | null)?.from?.pathname || '/';

  const onFinish = async (values: { username: string; password: string }) => {
    setSubmitting(true);
    setErrorMsg(null);
    setSuccessMsg(null);
    try {
      const auth = await apiEndpoints.login(values);
      setAuth(auth);
      navigate(fromPath === '/login' ? '/' : fromPath, { replace: true });
    } catch (error) {
      setErrorMsg(getApiErrorMessage(error, 'Đăng nhập thất bại.'));
    } finally {
      setSubmitting(false);
    }
  };

  const handleOpenForgotModal = () => {
    const currentUsername = (loginForm.getFieldValue('username') as string | undefined)?.trim() ?? '';
    setForgotTab('request');
    setRequestFeedback(null);
    setRequestError(null);
    setResetError(null);
    requestForm.setFieldsValue({ username: currentUsername, note: '' });
    codeForm.setFieldsValue({
      username: currentUsername,
      resetCode: '',
      newPassword: '',
      confirmPassword: '',
    });
    setForgotModalOpen(true);
  };

  const handleRequestReset = async (values: { username: string; note?: string }) => {
    setRequestSubmitting(true);
    setRequestError(null);
    setRequestFeedback(null);
    try {
      const res = await apiEndpoints.forgotPassword({
        username: values.username.trim(),
        note: values.note?.trim() || null,
      });
      setRequestFeedback(res.message);
      codeForm.setFieldValue('username', values.username.trim());
    } catch (error) {
      setRequestError(getApiErrorMessage(error, 'Không thể gửi yêu cầu đặt lại mật khẩu.'));
    } finally {
      setRequestSubmitting(false);
    }
  };

  const handleResetWithCode = async (values: {
    username: string;
    resetCode: string;
    newPassword: string;
    confirmPassword: string;
  }) => {
    setResetSubmitting(true);
    setResetError(null);
    try {
      await apiEndpoints.resetPasswordWithCode({
        username: values.username.trim(),
        resetCode: values.resetCode.trim(),
        newPassword: values.newPassword,
      });
      setForgotModalOpen(false);
      loginForm.setFieldsValue({
        username: values.username.trim(),
        password: '',
      });
      setErrorMsg(null);
      setSuccessMsg('Đặt lại mật khẩu thành công. Vui lòng đăng nhập bằng mật khẩu mới.');
    } catch (error) {
      setResetError(getApiErrorMessage(error, 'Không thể đặt lại mật khẩu. Vui lòng kiểm tra mã đặt lại.'));
    } finally {
      setResetSubmitting(false);
    }
  };

  const handleOpenLanModal = async () => {
    if (isDesktopShell) {
      await desktopBridge.openLanConfig();
      await useAppConfigStore.getState().hydrate();
      return;
    }
    setDraftServerUrl(serverUrl);
    setLanTestFeedback(null);
    setLanModalOpen(true);
  };

  const handleTestLan = async () => {
    setTestingLan(true);
    const res = await desktopBridge.testServerConnection(draftServerUrl);
    setLanTestFeedback({ ok: res.isHealthy, text: res.message });
    setTestingLan(false);
  };

  const handleSaveLan = async () => {
    await setServerUrl(draftServerUrl);
    setLanModalOpen(false);
  };

  return (
    <div className="min-h-screen bg-[#F4F6F8] flex items-center justify-center p-4">
      <div className="w-full max-w-[880px] bg-white border border-slate-200 rounded-lg shadow-sm overflow-hidden grid grid-cols-1 md:grid-cols-12">
        {/* Cột thông tin FinDesk bên trái */}
        <div className="md:col-span-5 bg-[#0070F4] text-white p-7 flex flex-col justify-between">
          <div>
            <div className="flex items-center gap-2.5 mb-6">
              <div className="w-9 h-9 rounded-md bg-white text-[#0070F4] font-bold text-base flex items-center justify-center">
                FD
              </div>
              <div>
                <div className="font-bold text-lg leading-tight">FinDesk</div>
                <div className="text-xs text-blue-100">Kế toán & Bán hàng Nội địa</div>
              </div>
            </div>

            <h1 className="text-xl font-semibold text-white leading-snug m-0 mb-3">
              Vận hành đa máy trạm trên mạng LAN nội bộ
            </h1>
            <p className="text-xs text-blue-100 leading-relaxed m-0">
              Tính giá vốn bình quân gia quyền di động, kiểm soát công nợ theo sổ cái và in tách biệt
              Phiếu giao hàng (ẩn giá) cùng Hóa đơn bán hàng từ cùng một chứng từ.
            </p>
          </div>

          <div className="mt-8 pt-4 border-t border-white/20 space-y-1.5 text-xs">
            <div className="flex items-center justify-between text-blue-100">
              <span>Máy trạm:</span>
              <span className="font-medium text-white">{machineName}</span>
            </div>
            <div className="flex items-center justify-between text-blue-100">
              <span>Chế độ:</span>
              <Tag color="blue" className="m-0 border-0 bg-white/20 text-white">
                {mode === 'Server' ? 'Máy chủ' : 'Máy trạm LAN'}
              </Tag>
            </div>
            <div className="flex items-center justify-between text-blue-100">
              <span>Máy chủ:</span>
              <span className="font-medium text-white">{formatServerDisplayLabel(serverUrl, mode)}</span>
            </div>
          </div>
        </div>

        {/* Form đăng nhập bên phải */}
        <div className="md:col-span-7 p-7 sm:p-9 flex flex-col justify-center">
          <div className="mb-6">
            <h2 className="text-xl font-semibold text-slate-900 m-0">Đăng nhập hệ thống</h2>
            <p className="text-xs text-slate-500 mt-1 mb-0">
              Sử dụng tài khoản nội bộ được cấp để làm việc trên máy chủ FinDesk.
            </p>
          </div>

          {successMsg && (
            <Alert
              type="success"
              showIcon
              message={successMsg}
              className="mb-4"
            />
          )}

          {errorMsg && (
            <Alert
              type="error"
              showIcon
              message={errorMsg}
              className="mb-4"
            />
          )}

          <Form form={loginForm} layout="vertical" onFinish={onFinish} size="large" requiredMark={false}>
            <Form.Item
              name="username"
              label={<span className="text-xs font-medium text-slate-700">Tên đăng nhập</span>}
              rules={[{ required: true, message: 'Vui lòng nhập tên đăng nhập' }]}
            >
              <Input
                prefix={<UserOutlined className="text-slate-400" />}
                placeholder="Nhập tên đăng nhập"
                autoComplete="username"
                autoFocus
              />
            </Form.Item>

            <Form.Item
              name="password"
              label={
                <div className="w-full flex items-center justify-between gap-2">
                  <span className="text-xs font-medium text-slate-700">Mật khẩu</span>
                  <button
                    type="button"
                    onClick={handleOpenForgotModal}
                    className="text-xs font-medium text-[#0070F4] hover:text-[#0052CC] bg-transparent border-0 p-0 cursor-pointer"
                  >
                    Quên mật khẩu?
                  </button>
                </div>
              }
              rules={[{ required: true, message: 'Vui lòng nhập mật khẩu' }]}
            >
              <Input.Password
                prefix={<LockOutlined className="text-slate-400" />}
                placeholder="Nhập mật khẩu"
                autoComplete="current-password"
              />
            </Form.Item>

            <Button
              type="primary"
              htmlType="submit"
              block
              loading={submitting}
              className="font-semibold mt-2"
            >
              Đăng nhập
            </Button>
          </Form>

          <div className="mt-5 pt-4 border-t border-slate-100 flex items-center justify-between gap-2">
            <span className="text-xs text-slate-500">
              Kết nối tới <strong className="text-slate-700">{formatServerDisplayLabel(serverUrl, mode)}</strong>
            </span>
            <Button
              type="link"
              size="small"
              icon={<DesktopOutlined />}
              onClick={() => void handleOpenLanModal()}
              className="px-0 text-xs"
            >
              Cấu hình IP Máy chủ LAN
            </Button>
          </div>
          {versionQuery.data?.serverVersion && (
            <div className="mt-2 text-center text-[11px] text-slate-400">
              FinDesk v{versionQuery.data.serverVersion}
            </div>
          )}
        </div>
      </div>

      <Modal
        title="Cấu hình Địa chỉ Máy chủ LAN"
        open={lanModalOpen}
        onCancel={() => setLanModalOpen(false)}
        footer={[
          <Button key="test" loading={testingLan} onClick={() => void handleTestLan()}>
            Kiểm tra kết nối
          </Button>,
          <Button key="cancel" onClick={() => setLanModalOpen(false)}>
            Đóng
          </Button>,
          <Button key="save" type="primary" onClick={() => void handleSaveLan()}>
            Lưu địa chỉ
          </Button>,
        ]}
      >
        <div className="space-y-3 py-2">
          <div>
            <label className="block text-xs font-medium text-slate-700 mb-1">
              Địa chỉ Máy chủ FinDesk
            </label>
            <Input
              value={draftServerUrl}
              onChange={(e) => setDraftServerUrl(e.target.value)}
              placeholder="http://192.168.1.100:5000"
            />
          </div>
          {lanTestFeedback && (
            <Alert
              type={lanTestFeedback.ok ? 'success' : 'error'}
              icon={lanTestFeedback.ok ? <CheckCircleOutlined /> : undefined}
              showIcon
              message={lanTestFeedback.text}
            />
          )}
        </div>
      </Modal>

      <Modal
        title={
          <span className="flex items-center gap-2">
            <KeyOutlined className="text-[#0070F4]" />
            Đặt lại mật khẩu tài khoản
          </span>
        }
        open={forgotModalOpen}
        onCancel={() => setForgotModalOpen(false)}
        footer={null}
        destroyOnClose
      >
        <Tabs
          activeKey={forgotTab}
          onChange={(k) => setForgotTab(k as 'request' | 'code')}
          items={[
            {
              key: 'request',
              label: '1. Gửi yêu cầu tới Quản trị viên',
              children: (
                <div className="space-y-3 pt-1">
                  <p className="text-xs text-slate-600 m-0">
                    FinDesk vận hành nội bộ trên mạng LAN. Hãy gửi yêu cầu để Quản trị viên cấp mã
                    đặt lại mật khẩu một lần hoặc đặt lại mật khẩu tạm thời cho bạn.
                  </p>

                  {requestError && <Alert type="error" showIcon message={requestError} />}
                  {requestFeedback && (
                    <Alert
                      type="success"
                      showIcon
                      message={requestFeedback}
                      action={
                        <Button
                          size="small"
                          type="link"
                          onClick={() => setForgotTab('code')}
                        >
                          Nhập mã đặt lại →
                        </Button>
                      }
                    />
                  )}

                  <Form
                    form={requestForm}
                    layout="vertical"
                    onFinish={(vals) => void handleRequestReset(vals)}
                    requiredMark={false}
                  >
                    <Form.Item
                      name="username"
                      label={<span className="text-xs font-medium">Tên đăng nhập</span>}
                      rules={[{ required: true, message: 'Vui lòng nhập tên đăng nhập' }]}
                    >
                      <Input
                        prefix={<UserOutlined className="text-slate-400" />}
                        placeholder="Nhập tên đăng nhập cần đặt lại mật khẩu"
                      />
                    </Form.Item>
                    <Form.Item
                      name="note"
                      label={<span className="text-xs font-medium">Ghi chú (tùy chọn)</span>}
                    >
                      <Input.TextArea
                        rows={2}
                        maxLength={300}
                        placeholder="VD: Quên mật khẩu máy thu ngân quầy 1 — Nguyễn Văn A"
                      />
                    </Form.Item>
                    <div className="flex justify-end gap-2">
                      <Button onClick={() => setForgotModalOpen(false)}>Đóng</Button>
                      <Button
                        type="primary"
                        htmlType="submit"
                        icon={<SendOutlined />}
                        loading={requestSubmitting}
                      >
                        Gửi yêu cầu
                      </Button>
                    </div>
                  </Form>
                </div>
              ),
            },
            {
              key: 'code',
              label: '2. Đã có mã đặt lại',
              children: (
                <div className="space-y-3 pt-1">
                  <p className="text-xs text-slate-600 m-0">
                    Nhập mã đặt lại 8 ký tự do Quản trị viên cấp (có hiệu lực 15 phút) để tự đặt
                    mật khẩu mới.
                  </p>

                  {resetError && <Alert type="error" showIcon message={resetError} />}

                  <Form
                    form={codeForm}
                    layout="vertical"
                    onFinish={(vals) => void handleResetWithCode(vals)}
                    requiredMark={false}
                  >
                    <Form.Item
                      name="username"
                      label={<span className="text-xs font-medium">Tên đăng nhập</span>}
                      rules={[{ required: true, message: 'Vui lòng nhập tên đăng nhập' }]}
                    >
                      <Input
                        prefix={<UserOutlined className="text-slate-400" />}
                        placeholder="Nhập tên đăng nhập"
                      />
                    </Form.Item>
                    <Form.Item
                      name="resetCode"
                      label={<span className="text-xs font-medium">Mã đặt lại mật khẩu</span>}
                      rules={[{ required: true, message: 'Vui lòng nhập mã đặt lại mật khẩu' }]}
                    >
                      <Input
                        prefix={<KeyOutlined className="text-slate-400" />}
                        placeholder="VD: ABCD-EFGH"
                        className="font-mono uppercase tracking-wider"
                      />
                    </Form.Item>
                    <Form.Item
                      name="newPassword"
                      label={<span className="text-xs font-medium">Mật khẩu mới</span>}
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
                      label={<span className="text-xs font-medium">Xác nhận mật khẩu mới</span>}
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
                    <div className="flex justify-end gap-2">
                      <Button onClick={() => setForgotModalOpen(false)}>Đóng</Button>
                      <Button
                        type="primary"
                        htmlType="submit"
                        loading={resetSubmitting}
                      >
                        Đặt lại mật khẩu
                      </Button>
                    </div>
                  </Form>
                </div>
              ),
            },
          ]}
        />
      </Modal>
    </div>
  );
}
