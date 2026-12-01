import { useEffect, useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Alert,
  Button,
  Card,
  Form,
  Input,
  Modal,
  Select,
  Space,
  Switch,
  Tabs,
  Tag,
  message,
} from 'antd';
import {
  BankOutlined,
  CheckCircleOutlined,
  CloudServerOutlined,
  DesktopOutlined,
  HistoryOutlined,
  KeyOutlined,
  LockOutlined,
  PlusOutlined,
  PrinterOutlined,
  SaveOutlined,
  UserOutlined,
} from '@ant-design/icons';
import { apiEndpoints } from '../../api/endpoints';
import { getApiErrorMessage } from '../../api/httpClient';
import { lanSignalRClient } from '../../api/signalrClient';
import { desktopBridge } from '../../bridge/desktopBridge';
import { CompactDataTable } from '../../components/layout/CompactDataTable';
import { dispatchSinglePrint } from '../../print-templates/printDispatcher';
import { buildCompanyInfoFromSettings } from '../../print-templates/printRenderer';
import { PAPER_SIZE_OPTIONS } from '../../print-templates/printStyles';
import type { PaperSize } from '../../print-templates/printTypes';
import { useAppConfigStore } from '../../stores/useAppConfigStore';
import { useAuthStore } from '../../stores/useAuthStore';
import { usePrintSettingsStore } from '../../stores/usePrintSettingsStore';
import type {
  CreateUserRequest,
  SalesInvoiceDetailDto,
  SystemSettingDto,
  UserDto,
} from '../../types/api';
import { formatDateTime, formatRoleLabel } from '../../utils/formatters';
import {
  createVietQrSvgData,
  fetchVietQrBanks,
  readCachedVietQrBanks,
  VIETQR_BANKS,
} from '../../utils/vietQr';
import { AuditLogsTab } from './AuditLogsTab';
import { BackupRestoreTab } from './BackupRestoreTab';
import { PeriodLockTab } from './PeriodLockTab';

export function SettingsPage() {
  const queryClient = useQueryClient();
  const currentUser = useAuthStore((s) => s.user);
  const isAdmin = currentUser?.role === 'Admin';
  const canManagePeriodLock = isAdmin || currentUser?.role === 'Accountant';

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

  const deliveryPrinterName = usePrintSettingsStore((s) => s.deliveryPrinterName);
  const deliveryPaperSize = usePrintSettingsStore((s) => s.deliveryPaperSize);
  const invoicePrinterName = usePrintSettingsStore((s) => s.invoicePrinterName);
  const invoicePaperSize = usePrintSettingsStore((s) => s.invoicePaperSize);
  const autoPrintBothOnF9 = usePrintSettingsStore((s) => s.autoPrintBothOnF9);
  const silentPrint = usePrintSettingsStore((s) => s.silentPrint);
  const setSilentPrint = usePrintSettingsStore((s) => s.setSilentPrint);
  const saveLocalPrintSettings = usePrintSettingsStore((s) => s.saveLocalPrintSettings);

  const [draftDeliveryPrinter, setDraftDeliveryPrinter] = useState(deliveryPrinterName);
  const [draftDeliveryPaper, setDraftDeliveryPaper] = useState<PaperSize>(deliveryPaperSize);
  const [draftInvoicePrinter, setDraftInvoicePrinter] = useState(invoicePrinterName);
  const [draftInvoicePaper, setDraftInvoicePaper] = useState<PaperSize>(invoicePaperSize);
  const [draftAutoF9, setDraftAutoF9] = useState(autoPrintBothOnF9);
  const [draftSilentPrint, setDraftSilentPrint] = useState(silentPrint);
  const [savingPrintPrefs, setSavingPrintPrefs] = useState(false);
  const [testingTemplate, setTestingTemplate] = useState<'delivery' | 'invoice' | null>(null);

  const [companyNameDraft, setCompanyNameDraft] = useState('');
  const [companyPhoneDraft, setCompanyPhoneDraft] = useState('');
  const [companyAddressDraft, setCompanyAddressDraft] = useState('');
  const [bankBinDraft, setBankBinDraft] = useState('');
  const [bankNameDraft, setBankNameDraft] = useState('');
  const [bankAccountDraft, setBankAccountDraft] = useState('');
  const [bankAccountNameDraft, setBankAccountNameDraft] = useState('');
  const [deliveryFooterDraft, setDeliveryFooterDraft] = useState('');
  const [invoiceFooterDraft, setInvoiceFooterDraft] = useState('');
  const [savingCompany, setSavingCompany] = useState(false);

  useEffect(() => {
    setDraftDeliveryPrinter(deliveryPrinterName);
    setDraftDeliveryPaper(deliveryPaperSize);
    setDraftInvoicePrinter(invoicePrinterName);
    setDraftInvoicePaper(invoicePaperSize);
    setDraftAutoF9(autoPrintBothOnF9);
  }, [
    deliveryPrinterName,
    deliveryPaperSize,
    invoicePrinterName,
    invoicePaperSize,
    autoPrintBothOnF9,
  ]);

  useEffect(() => {
    setDraftSilentPrint(silentPrint);
  }, [silentPrint]);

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

  const [refreshingBanks, setRefreshingBanks] = useState(false);

  const vietQrBanksQuery = useQuery({
    queryKey: ['vietqr-banks'],
    queryFn: () => fetchVietQrBanks(),
    initialData: () => {
      const cached = readCachedVietQrBanks();
      return cached?.banks.length
        ? { banks: cached.banks, source: 'cache' as const, cachedAt: cached.cachedAt }
        : { banks: VIETQR_BANKS, source: 'fallback' as const };
    },
    initialDataUpdatedAt: () => {
      const cached = readCachedVietQrBanks();
      return cached?.isFresh ? cached.cachedAt : 0;
    },
    staleTime: 24 * 60 * 60 * 1000,
  });

  const vietQrBanks = vietQrBanksQuery.data.banks;
  const vietQrBanksSource = vietQrBanksQuery.data.source;

  const handleRefreshVietQrBanks = async () => {
    setRefreshingBanks(true);
    try {
      const result = await fetchVietQrBanks({ forceRefresh: true });
      queryClient.setQueryData(['vietqr-banks'], result);
      if (result.source === 'api') {
        message.success(`Đã cập nhật ${result.banks.length} ngân hàng hỗ trợ VietQR.`);
      } else {
        message.info(
          `Không kết nối được VietQR API — đang dùng ${result.banks.length} ngân hàng ${
            result.source === 'cache' ? 'từ bộ nhớ đệm cục bộ' : 'mặc định (Offline)'
          }.`,
        );
      }
    } finally {
      setRefreshingBanks(false);
    }
  };

  const companyInfoFromApi = useMemo(
    () => buildCompanyInfoFromSettings(settingsQuery.data),
    [settingsQuery.data],
  );

  useEffect(() => {
    if (!settingsQuery.data) return;
    setCompanyNameDraft(companyInfoFromApi.name);
    setCompanyPhoneDraft(companyInfoFromApi.phone);
    setCompanyAddressDraft(companyInfoFromApi.address);
    setBankBinDraft(companyInfoFromApi.bankBin);
    setBankNameDraft(companyInfoFromApi.bankName);
    setBankAccountDraft(companyInfoFromApi.bankAccount);
    setBankAccountNameDraft(companyInfoFromApi.bankAccountName);
    setDeliveryFooterDraft(companyInfoFromApi.deliveryFooterNote);
    setInvoiceFooterDraft(companyInfoFromApi.invoiceFooterNote);
  }, [settingsQuery.data, companyInfoFromApi]);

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

  const handleSavePrinterPrefs = async () => {
    setSavingPrintPrefs(true);
    try {
      await saveLocalPrintSettings({
        deliveryPrinterName: draftDeliveryPrinter,
        deliveryPaperSize: draftDeliveryPaper,
        invoicePrinterName: draftInvoicePrinter,
        invoicePaperSize: draftInvoicePaper,
        autoPrintBothOnF9: draftAutoF9,
        silentPrint: draftSilentPrint,
      });
      message.success('Đã lưu cấu hình máy in & khổ giấy cục bộ cho máy trạm này.');
    } catch (err) {
      message.error(getApiErrorMessage(err, 'Không lưu được cấu hình máy in.'));
    } finally {
      setSavingPrintPrefs(false);
    }
  };

  const handleSaveCompanyAndQr = async () => {
    setSavingCompany(true);
    try {
      const pairs: Array<[string, string]> = [
        ['Company.Name', companyNameDraft.trim() || 'Công ty TNHH FinDesk'],
        ['Company.Phone', companyPhoneDraft.trim()],
        ['Company.Address', companyAddressDraft.trim()],
        ['Company.BankBin', bankBinDraft.trim()],
        ['Company.BankName', bankNameDraft.trim()],
        ['Company.BankAccount', bankAccountDraft.trim()],
        ['Company.BankAccountName', bankAccountNameDraft.trim()],
        ['Delivery.FooterNote', deliveryFooterDraft.trim()],
        ['Invoice.FooterNote', invoiceFooterDraft.trim()],
      ];
      for (const [key, value] of pairs) {
        await apiEndpoints.upsertSystemSetting(key, { value, dataType: 'string' });
      }
      await queryClient.invalidateQueries({ queryKey: ['system-settings'] });
      message.success('Đã lưu thông tin doanh nghiệp, chân trang và tài khoản VietQR cho toàn hệ thống.');
    } catch (err) {
      message.error(getApiErrorMessage(err, 'Không thể lưu thông tin mẫu in.'));
    } finally {
      setSavingCompany(false);
    }
  };

  const handleTestPrintSample = async (template: 'delivery' | 'invoice') => {
    setTestingTemplate(template);
    try {
      await saveLocalPrintSettings({
        deliveryPrinterName: draftDeliveryPrinter,
        deliveryPaperSize: draftDeliveryPaper,
        invoicePrinterName: draftInvoicePrinter,
        invoicePaperSize: draftInvoicePaper,
        autoPrintBothOnF9: draftAutoF9,
        silentPrint: draftSilentPrint,
      });

      const sampleInvoice: SalesInvoiceDetailDto = {
        id: '00000000-0000-0000-0000-000000000001',
        code: 'HD-MAU-0001',
        customerId: '00000000-0000-0000-0000-000000000002',
        customerCode: 'KH-0001',
        customerName: 'Công ty Xây dựng Minh Phát',
        customerPhone: '0901 234 567',
        invoiceDate: new Date().toISOString(),
        recipientName: 'Anh Minh (Công trình Quận 7)',
        deliveryPhone: '0901 234 567',
        deliveryAddress: '125 Nguyễn Văn Linh, Quận 7, TP.HCM',
        subTotal: 1_550_000,
        discount: 50_000,
        totalAmount: 1_500_000,
        paidAmount: 1_000_000,
        oldDebt: 500_000,
        newDebt: 1_000_000,
        status: 'Completed',
        notes: 'Phiếu in kiểm tra cấu hình máy in',
        cancelReason: null,
        cancelledAt: null,
        cancelledBy: null,
        createdAt: new Date().toISOString(),
        createdBy: currentUser?.fullName || 'Admin',
        items: [
          {
            id: 'line-1',
            productId: 'p-1',
            productSku: 'TH-4080',
            productName: 'Thép hộp mạ kẽm 40x80 x 1.4ly',
            unitName: 'Cây',
            specification: 'Dài 6m',
            quantity: 5,
            unitPrice: 250_000,
            discountAmount: 0,
            totalLineAmount: 1_250_000,
            notes: 'Kiểm tra kỹ độ dày',
          },
          {
            id: 'line-2',
            productId: 'p-2',
            productSku: 'QH-355',
            productName: 'Que hàn Kim Tín KT-421 3.2mm',
            unitName: 'Hộp',
            specification: '5kg/hộp',
            quantity: 2,
            unitPrice: 150_000,
            discountAmount: 0,
            totalLineAmount: 300_000,
            notes: null,
          },
        ],
        paymentVouchers: [],
      };

      const outcome = await dispatchSinglePrint(sampleInvoice, template, {
        settings: settingsQuery.data,
        paperSizeOverride: template === 'delivery' ? draftDeliveryPaper : draftInvoicePaper,
      });
      if (outcome.success) {
        message.success(outcome.message);
      } else {
        message.warning(outcome.message);
      }
    } finally {
      setTestingTemplate(null);
    }
  };

  const previewSampleQr = useMemo(
    () =>
      bankBinDraft && bankAccountDraft
        ? createVietQrSvgData({
            bankBin: bankBinDraft,
            accountNumber: bankAccountDraft,
            amount: 1_500_000,
            description: 'TT HD-MAU-0001',
          })
        : null,
    [bankBinDraft, bankAccountDraft],
  );

  const printerOptions = useMemo(
    () => [
      {
        value: '',
        label: defaultPrinter
          ? `Máy in mặc định hệ thống (${defaultPrinter})`
          : 'Máy in mặc định hệ thống',
      },
      ...printers.map((p) => ({ value: p, label: p })),
    ],
    [printers, defaultPrinter],
  );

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
                {isDesktopShell ? 'Ứng dụng FinDesk Desktop' : 'Trình duyệt Web'}
              </div>
            </div>
            <div>
              <div className="text-slate-500">Chế độ</div>
              <div className="font-semibold text-slate-900 mt-0.5">
                {mode === 'Server' ? 'Máy chủ (Server)' : 'Máy trạm LAN (Client)'}
              </div>
            </div>
            <div>
              <div className="text-slate-500">Tên máy trạm</div>
              <div className="font-semibold text-slate-900 mt-0.5">{machineName}</div>
            </div>
            <div>
              <div className="text-slate-500">Địa chỉ máy chủ</div>
              <div className="font-semibold text-[#0070F4] mt-0.5 break-all">{serverUrl}</div>
            </div>
          </div>

          <div>
            <label className="block text-xs font-medium text-slate-700 mb-1">
              Địa chỉ Máy chủ FinDesk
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
                Cấu hình kết nối Desktop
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
            Máy in cục bộ trên máy trạm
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
            description="Để liệt kê danh sách máy in Windows và in nhanh trực tiếp, hãy mở bằng ứng dụng FinDesk Desktop."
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

  const printTabContent = (
    <div className="grid grid-cols-1 lg:grid-cols-2 gap-4 items-start">
      <Card
        size="small"
        title={
          <span className="flex items-center gap-2 text-sm font-semibold">
            <PrinterOutlined className="text-[#0070F4]" />
            Máy in & Khổ giấy Cục bộ (Máy trạm: {machineName})
          </span>
        }
        extra={
          <Button size="small" onClick={() => void refreshPrinters()}>
            Làm mới máy in
          </Button>
        }
      >
        <div className="space-y-4">
          {!isDesktopShell && (
            <Alert
              type="info"
              showIcon
              className="text-xs"
              message="Đang sử dụng qua trình duyệt web"
              description="Cấu hình khổ giấy vẫn áp dụng cho bản in PDF hoặc qua trình duyệt. Để chọn đích danh máy in Windows và in nhanh trực tiếp, hãy mở bằng ứng dụng FinDesk Desktop."
            />
          )}

          <div className="flex items-center justify-between gap-3 p-3 rounded-md border border-slate-200 bg-white">
            <div>
              <div className="text-xs font-semibold text-slate-900">
                In nhanh (bỏ qua hộp thoại xem trước)
              </div>
              <div className="text-[11px] text-slate-500">
                {draftSilentPrint
                  ? 'Gửi thẳng lệnh in tới máy in đã chọn trên máy trạm này.'
                  : 'Mở hộp thoại xem trước khi in của hệ thống để chọn máy in hoặc lưu PDF.'}
              </div>
            </div>
            <Switch
              checked={draftSilentPrint}
              onChange={(checked) => {
                setDraftSilentPrint(checked);
                void setSilentPrint(checked);
              }}
            />
          </div>

          {/* Mẫu 1: Phiếu Giao Hàng */}
          <div className="p-3 rounded-md border border-slate-200 bg-slate-50/70 space-y-2.5">
            <div className="flex items-center justify-between gap-2">
              <div>
                <div className="text-xs font-bold text-slate-900">
                  Mẫu 1: Phiếu Giao Hàng (Ẩn toàn bộ giá & công nợ)
                </div>
                <div className="text-[11px] text-slate-500">
                  Gửi máy in kho / vận chuyển khi bấm F9 hoặc Alt + 1
                </div>
              </div>
              <Button
                size="small"
                icon={<PrinterOutlined />}
                loading={testingTemplate === 'delivery'}
                onClick={() => void handleTestPrintSample('delivery')}
              >
                In thử Mẫu 1
              </Button>
            </div>

            <div className="grid grid-cols-1 sm:grid-cols-2 gap-2.5">
              <div>
                <div className="text-[11px] font-medium text-slate-600 mb-1">Máy in đích</div>
                <Select
                  size="small"
                  className="w-full"
                  showSearch
                  disabled={!draftSilentPrint}
                  optionFilterProp="label"
                  value={draftDeliveryPrinter}
                  onChange={setDraftDeliveryPrinter}
                  options={printerOptions}
                />
                {!draftSilentPrint && (
                  <div className="text-[11px] text-slate-500 mt-1">
                    Máy in sẽ được chọn trực tiếp trên hộp thoại in của hệ thống/trình duyệt.
                  </div>
                )}
              </div>
              <div>
                <div className="text-[11px] font-medium text-slate-600 mb-1">Khổ giấy</div>
                <Select<PaperSize>
                  size="small"
                  className="w-full"
                  value={draftDeliveryPaper}
                  onChange={setDraftDeliveryPaper}
                  options={PAPER_SIZE_OPTIONS}
                />
              </div>
            </div>
          </div>

          {/* Mẫu 2: Phiếu Tính Tiền */}
          <div className="p-3 rounded-md border border-slate-200 bg-slate-50/70 space-y-2.5">
            <div className="flex items-center justify-between gap-2">
              <div>
                <div className="text-xs font-bold text-slate-900">
                  Mẫu 2: Phiếu Tính Tiền / Hóa đơn (Đủ giá, nợ & VietQR)
                </div>
                <div className="text-[11px] text-slate-500">
                  Gửi máy in quầy thu ngân khi bấm F9 hoặc Alt + 2
                </div>
              </div>
              <Button
                size="small"
                icon={<PrinterOutlined />}
                loading={testingTemplate === 'invoice'}
                onClick={() => void handleTestPrintSample('invoice')}
              >
                In thử Mẫu 2
              </Button>
            </div>

            <div className="grid grid-cols-1 sm:grid-cols-2 gap-2.5">
              <div>
                <div className="text-[11px] font-medium text-slate-600 mb-1">Máy in đích</div>
                <Select
                  size="small"
                  className="w-full"
                  showSearch
                  disabled={!draftSilentPrint}
                  optionFilterProp="label"
                  value={draftInvoicePrinter}
                  onChange={setDraftInvoicePrinter}
                  options={printerOptions}
                />
                {!draftSilentPrint && (
                  <div className="text-[11px] text-slate-500 mt-1">
                    Máy in sẽ được chọn trực tiếp trên hộp thoại in của hệ thống/trình duyệt.
                  </div>
                )}
              </div>
              <div>
                <div className="text-[11px] font-medium text-slate-600 mb-1">Khổ giấy</div>
                <Select<PaperSize>
                  size="small"
                  className="w-full"
                  value={draftInvoicePaper}
                  onChange={setDraftInvoicePaper}
                  options={PAPER_SIZE_OPTIONS}
                />
              </div>
            </div>
          </div>

          <div className="flex items-center justify-between px-1 py-1.5 border-t border-slate-100">
            <div>
              <div className="text-xs font-semibold text-slate-800">
                Tự động in tuần tự cả 2 mẫu khi nhấn F9 trên POS
              </div>
              <div className="text-[11px] text-slate-500">
                Mẫu 1 vào hàng đợi trước, sau đó tự động chuyển sang Mẫu 2 để không bị chồng lệnh in.
              </div>
            </div>
            <Switch checked={draftAutoF9} onChange={setDraftAutoF9} />
          </div>

          <Button
            type="primary"
            icon={<SaveOutlined />}
            loading={savingPrintPrefs}
            onClick={() => void handleSavePrinterPrefs()}
          >
            Lưu cấu hình máy in máy trạm
          </Button>
        </div>
      </Card>

      <Card
        size="small"
        title={
          <span className="flex items-center gap-2 text-sm font-semibold">
            <BankOutlined className="text-[#0070F4]" />
            Thông tin Cửa hàng, Chân trang & QR Chuyển khoản VietQR
          </span>
        }
      >
        <div className="space-y-3 text-xs">
          {!isAdmin && (
            <Alert
              type="warning"
              showIcon
              message="Chỉ Quản trị viên mới được sửa thông tin doanh nghiệp và tài khoản VietQR dùng chung toàn LAN."
            />
          )}

          <div className="grid grid-cols-1 sm:grid-cols-2 gap-2.5">
            <div>
              <div className="font-medium text-slate-700 mb-1">Tên cửa hàng / Công ty</div>
              <Input
                size="small"
                disabled={!isAdmin}
                value={companyNameDraft}
                onChange={(e) => setCompanyNameDraft(e.target.value)}
                placeholder="VD: Công ty TNHH Thương mại Minh Phát"
              />
            </div>
            <div>
              <div className="font-medium text-slate-700 mb-1">Số điện thoại in trên phiếu</div>
              <Input
                size="small"
                disabled={!isAdmin}
                value={companyPhoneDraft}
                onChange={(e) => setCompanyPhoneDraft(e.target.value)}
                placeholder="VD: 0909 123 456"
              />
            </div>
          </div>

          <div>
            <div className="font-medium text-slate-700 mb-1">Địa chỉ doanh nghiệp / Kho hàng</div>
            <Input
              size="small"
              disabled={!isAdmin}
              value={companyAddressDraft}
              onChange={(e) => setCompanyAddressDraft(e.target.value)}
              placeholder="Số nhà, đường, quận/huyện, tỉnh/thành..."
            />
          </div>

          <div className="p-3 rounded-md border border-slate-200 bg-slate-50 space-y-2.5">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <div className="font-semibold text-slate-800">Cấu hình Tài khoản VietQR Động</div>
              <div className="flex items-center gap-1.5">
                <Tag
                  color={
                    vietQrBanksSource === 'api'
                      ? 'green'
                      : vietQrBanksSource === 'cache'
                        ? 'blue'
                        : 'default'
                  }
                  className="m-0 text-[10px]"
                >
                  {vietQrBanks.length} ngân hàng (
                  {vietQrBanksSource === 'api'
                    ? 'VietQR'
                    : vietQrBanksSource === 'cache'
                      ? 'Bộ nhớ đệm'
                      : 'Mặc định'}
                  )
                </Tag>
                <Button
                  size="small"
                  type="link"
                  className="px-1 h-auto text-[11px]"
                  loading={refreshingBanks}
                  onClick={() => void handleRefreshVietQrBanks()}
                >
                  Cập nhật DS
                </Button>
              </div>
            </div>
            <div className="grid grid-cols-1 sm:grid-cols-3 gap-3 items-start">
              <div className="sm:col-span-2 space-y-2">
                <div>
                  <div className="text-[11px] font-medium text-slate-600 mb-1">Ngân hàng</div>
                  <Select
                    size="small"
                    className="w-full"
                    allowClear
                    showSearch
                    disabled={!isAdmin}
                    optionFilterProp="label"
                    placeholder="Chọn ngân hàng..."
                    value={bankBinDraft || undefined}
                    onChange={(bin) => {
                      const found = vietQrBanks.find((b) => b.bin === bin);
                      setBankBinDraft(bin ?? '');
                      setBankNameDraft(found?.shortName ?? '');
                    }}
                    options={vietQrBanks.map((b) => ({
                      value: b.bin,
                      label: `${b.shortName}${b.code ? ` / ${b.code}` : ''} (${b.bin}) — ${b.name}`,
                    }))}
                  />
                </div>
                <div>
                  <div className="text-[11px] font-medium text-slate-600 mb-1">Số tài khoản</div>
                  <Input
                    size="small"
                    disabled={!isAdmin}
                    value={bankAccountDraft}
                    onChange={(e) => setBankAccountDraft(e.target.value)}
                    placeholder="VD: 1012345678"
                  />
                </div>
                <div>
                  <div className="text-[11px] font-medium text-slate-600 mb-1">Tên chủ tài khoản</div>
                  <Input
                    size="small"
                    disabled={!isAdmin}
                    value={bankAccountNameDraft}
                    onChange={(e) => setBankAccountNameDraft(e.target.value)}
                    placeholder="NGUYEN VAN A"
                  />
                </div>
              </div>

              <div className="flex flex-col items-center justify-center p-2 bg-white border border-slate-200 rounded min-h-[145px]">
                {previewSampleQr ? (
                  <>
                    <svg
                      viewBox={`0 0 ${previewSampleQr.viewBoxSize} ${previewSampleQr.viewBoxSize}`}
                      className="w-24 h-24"
                      shapeRendering="crispEdges"
                    >
                      <rect
                        width={previewSampleQr.viewBoxSize}
                        height={previewSampleQr.viewBoxSize}
                        fill="#ffffff"
                      />
                      <path d={previewSampleQr.rectsPath} fill="#000000" />
                    </svg>
                    <div className="text-[10px] text-slate-500 mt-1 text-center">
                      Xem trước VietQR cục bộ
                    </div>
                  </>
                ) : (
                  <div className="text-[11px] text-slate-400 text-center px-2">
                    Nhập Ngân hàng & STK để bật VietQR trên Phiếu tính tiền
                  </div>
                )}
              </div>
            </div>
          </div>

          <div className="grid grid-cols-1 sm:grid-cols-2 gap-2.5">
            <div>
              <div className="font-medium text-slate-700 mb-1">Chân trang Phiếu Giao Hàng</div>
              <Input.TextArea
                rows={2}
                size="small"
                disabled={!isAdmin}
                value={deliveryFooterDraft}
                onChange={(e) => setDeliveryFooterDraft(e.target.value)}
              />
            </div>
            <div>
              <div className="font-medium text-slate-700 mb-1">Chân trang Phiếu Tính Tiền</div>
              <Input.TextArea
                rows={2}
                size="small"
                disabled={!isAdmin}
                value={invoiceFooterDraft}
                onChange={(e) => setInvoiceFooterDraft(e.target.value)}
              />
            </div>
          </div>

          {isAdmin && (
            <Space>
              <Button
                type="primary"
                icon={<SaveOutlined />}
                loading={savingCompany}
                onClick={() => void handleSaveCompanyAndQr()}
              >
                Lưu thông tin Mẫu in & VietQR
              </Button>
            </Space>
          )}
        </div>
      </Card>
    </div>
  );

  const usersTabContent = (
    <div className="space-y-3">
      <div className="flex justify-between items-center bg-white border border-slate-200 rounded-md px-3.5 py-2.5">
        <div className="text-xs text-slate-600">
          Quản lý người dùng nội bộ & phân quyền xem giá vốn / lợi nhuận.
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
                label: `${formatRoleLabel(r.name)} — ${r.canViewCostAndProfit ? 'Xem được giá vốn' : 'Ẩn giá vốn / lợi nhuận'}`,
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
                <DesktopOutlined /> Kết nối LAN
              </span>
            ),
            children: lanTabContent,
          },
          {
            key: 'print',
            label: (
              <span className="flex items-center gap-1.5">
                <PrinterOutlined /> Thiết lập Máy in & Mẫu in
              </span>
            ),
            children: printTabContent,
          },
          ...(canManagePeriodLock
            ? [
                {
                  key: 'period-lock',
                  label: (
                    <span className="flex items-center gap-1.5">
                      <LockOutlined /> Khóa sổ định kỳ
                    </span>
                  ),
                  children: <PeriodLockTab />,
                },
              ]
            : []),
          ...(isAdmin
            ? [
                {
                  key: 'audit-logs',
                  label: (
                    <span className="flex items-center gap-1.5">
                      <HistoryOutlined /> Nhật ký thao tác
                    </span>
                  ),
                  children: <AuditLogsTab />,
                },
                {
                  key: 'backup-restore',
                  label: (
                    <span className="flex items-center gap-1.5">
                      <CloudServerOutlined /> Sao lưu & Phục hồi dữ liệu
                    </span>
                  ),
                  children: <BackupRestoreTab />,
                },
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
