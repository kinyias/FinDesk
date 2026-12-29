import { httpClient } from './httpClient';
import { getVietnamDateYmd } from '../utils/formatters';
import type {
  AdjustProductStockRequest,
  AdjustProductStockResult,
  AuditArchiveExecutionResultDto,
  AuditArchivePreviewResponse,
  AuditArchiveSettingsDto,
  AuditLogArchiveStatusResponse,
  AuditLogListResponse,
  AuthResponse,
  BackupExecutionResultDto,
  BackupSettingsDto,
  BackupStatusResponse,
  CashVoucherDto,
  CashVoucherListResponse,
  CategoryDto,
  CategoryTreeNodeDto,
  ChangePasswordRequest,
  CompletePurchaseInvoiceRequest,
  CompleteSalesInvoiceRequest,
  UpdateSalesInvoiceCustomerInfoRequest,
  CreateCashVoucherRequest,
  CreatePartnerRequest,
  CreateProductRequest,
  CreatePurchaseReturnRequest,
  CreateSalesReturnRequest,
  CreateUserRequest,
  CurrentUserDto,
  DebtSummaryReportResponse,
  DebtType,
  ForgotPasswordRequest,
  ForgotPasswordResponse,
  HealthResponse,
  InventorySummaryReportResponse,
  InvoiceStatus,
  IssueResetCodeResponse,
  LanClientsResponse,
  LoginRequest,
  OverviewDashboardResponse,
  PagedPartnerListResponse,
  PagedProductListResponse,
  PartnerDebtLedgerResponse,
  PartnerDto,
  PartnerOpenDebtResponse,
  PartnerQuickSearchDto,
  PartnerType,
  PasswordResetRequestDto,
  PaymentMethod,
  PeriodLockDto,
  PeriodLockStatusDto,
  ProductImportConfirmResponse,
  ProductImportPreviewResponse,
  ProductQuickSearchDto,
  ProductStockCardResponse,
  ProductStockDto,
  ProductSummaryDto,
  ProfitReportDimension,
  ProfitReportResponse,
  ProfitTimeGranularity,
  PurchaseInvoiceDetailDto,
  PurchaseInvoiceListResponse,
  PurchaseReturnDetailDto,
  PurchaseReturnListResponse,
  ResetPasswordWithCodeRequest,
  RestoreExecutionResultDto,
  ReturnablePurchaseInfoDto,
  ReturnableSalesInfoDto,
  RoleDto,
  SavePurchaseInvoiceRequest,
  SaveSalesInvoiceRequest,
  SalesInvoiceDetailDto,
  SalesInvoiceListResponse,
  SalesReturnDetailDto,
  SalesReturnListResponse,
  SaveStocktakeRequest,
  StocktakeDetailDto,
  StocktakeListResponse,
  StocktakePreviewStateItemDto,
  StocktakePreviewStateRequest,
  SystemSettingDto,
  UnitDto,
  UpdateApplyResultDto,
  UpdateAuditArchiveSettingsRequest,
  UpdateBackupSettingsRequest,
  UpdateCheckResultDto,
  UpdateDownloadResultDto,
  UpdateProgressDto,
  AppVersionInfoDto,
  UpdatePartnerRequest,
  UpdateProductRequest,
  UpdateUserRequest,
  UserDto,
  VoucherCategory,
  VoucherType,
} from '../types/api';

function saveBlobAsFile(blob: Blob, filename: string) {
  const url = window.URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = filename;
  document.body.appendChild(a);
  a.click();
  a.remove();
  window.URL.revokeObjectURL(url);
}

export const apiEndpoints = {
  health: async () => (await httpClient.get<HealthResponse>('/api/health')).data,

  login: async (payload: LoginRequest) =>
    (await httpClient.post<AuthResponse>('/api/auth/login', payload)).data,

  logout: async (refreshToken: string) => {
    await httpClient.post('/api/auth/logout', { refreshToken });
  },

  getMe: async () => (await httpClient.get<CurrentUserDto>('/api/auth/me')).data,

  changePassword: async (payload: ChangePasswordRequest) =>
    (await httpClient.post<AuthResponse>('/api/auth/change-password', payload)).data,

  forgotPassword: async (payload: ForgotPasswordRequest) =>
    (await httpClient.post<ForgotPasswordResponse>('/api/auth/forgot-password', payload)).data,

  resetPasswordWithCode: async (payload: ResetPasswordWithCodeRequest) => {
    await httpClient.post('/api/auth/reset-password', payload);
  },

  // Categories & Units
  getCategories: async (includeInactive = false) =>
    (await httpClient.get<CategoryDto[]>('/api/categories', { params: { includeInactive } })).data,

  getCategoryTree: async (includeInactive = false) =>
    (await httpClient.get<CategoryTreeNodeDto[]>('/api/categories/tree', { params: { includeInactive } })).data,

  createCategory: async (payload: { name: string; parentId?: string | null; description?: string | null; sortOrder?: number }) =>
    (await httpClient.post<CategoryDto>('/api/categories', payload)).data,

  updateCategory: async (id: string, payload: { name: string; parentId?: string | null; description?: string | null; sortOrder: number; isActive: boolean }) =>
    (await httpClient.put<CategoryDto>(`/api/categories/${id}`, payload)).data,

  deleteCategory: async (id: string) => {
    await httpClient.delete(`/api/categories/${id}`);
  },

  getUnits: async (includeInactive = false) =>
    (await httpClient.get<UnitDto[]>('/api/units', { params: { includeInactive } })).data,

  createUnit: async (payload: { name: string; description?: string | null }) =>
    (await httpClient.post<UnitDto>('/api/units', payload)).data,

  updateUnit: async (id: string, payload: { name: string; description?: string | null; isActive: boolean }) =>
    (await httpClient.put<UnitDto>(`/api/units/${id}`, payload)).data,

  deleteUnit: async (id: string) => {
    await httpClient.delete(`/api/units/${id}`);
  },

  // Products
  getProducts: async (params?: { search?: string; categoryId?: string | null; stockStatus?: string; isActive?: boolean | null }) =>
    (await httpClient.get<ProductSummaryDto[]>('/api/products', { params })).data,

  getProductsPaged: async (params?: {
    search?: string;
    categoryId?: string | null;
    stockStatus?: string;
    isActive?: boolean | null;
    page?: number;
    pageSize?: number;
  }) => (await httpClient.get<PagedProductListResponse>('/api/products/paged', { params })).data,

  quickSearchProducts: async (q: string, limit = 20) =>
    (await httpClient.get<ProductQuickSearchDto[]>('/api/products/quick-search', { params: { q, limit } })).data,

  getProductStocks: async (productIds: string[]) =>
    (await httpClient.post<ProductStockDto[]>('/api/products/stocks', productIds)).data,

  createProduct: async (payload: CreateProductRequest) =>
    (await httpClient.post<ProductSummaryDto>('/api/products', payload)).data,

  updateProduct: async (id: string, payload: UpdateProductRequest) =>
    (await httpClient.put<ProductSummaryDto>(`/api/products/${id}`, payload)).data,

  deleteProduct: async (id: string) =>
    (await httpClient.delete<{ softDeleted: boolean; message: string }>(`/api/products/${id}`)).data,

  setProductOpeningStock: async (id: string, payload: { quantity: number; unitCost: number; notes?: string | null }) =>
    (await httpClient.post<ProductSummaryDto>(`/api/products/${id}/opening-balance`, payload)).data,

  adjustProductStock: async (id: string, payload: AdjustProductStockRequest) =>
    (await httpClient.post<AdjustProductStockResult>(`/api/products/${id}/adjust-stock`, payload)).data,

  downloadProductImportTemplate: async () => {
    const res = await httpClient.get<Blob>('/api/products/import-template', { responseType: 'blob' });
    saveBlobAsFile(res.data, 'FinDesk_Mau_Import_HangHoa.xlsx');
  },

  previewProductImport: async (file: File) => {
    const formData = new FormData();
    formData.append('file', file);
    const res = await httpClient.post<ProductImportPreviewResponse>('/api/products/import/preview', formData, {
      headers: { 'Content-Type': 'multipart/form-data' },
    });
    return res.data;
  },

  confirmProductImport: async (file: File) => {
    const formData = new FormData();
    formData.append('file', file);
    const res = await httpClient.post<ProductImportConfirmResponse>('/api/products/import/confirm', formData, {
      headers: { 'Content-Type': 'multipart/form-data' },
    });
    return res.data;
  },

  exportProductsExcel: async (params?: { search?: string; categoryId?: string | null; stockStatus?: string; isActive?: boolean | null }) => {
    const res = await httpClient.get<Blob>('/api/products/export', { params, responseType: 'blob' });
    saveBlobAsFile(res.data, `FinDesk_HangHoa_${getVietnamDateYmd()}.xlsx`);
  },

  // Partners
  getPartners: async (params?: { partnerType?: PartnerType | null; search?: string; hasDebt?: boolean; isActive?: boolean | null }) =>
    (await httpClient.get<PartnerDto[]>('/api/partners', { params })).data,

  getPartnersPaged: async (params?: {
    partnerType?: PartnerType | null;
    search?: string;
    hasDebt?: boolean;
    isActive?: boolean | null;
    page?: number;
    pageSize?: number;
  }) => (await httpClient.get<PagedPartnerListResponse>('/api/partners/paged', { params })).data,

  quickSearchPartners: async (params?: { q?: string; partnerType?: PartnerType | null; limit?: number }) =>
    (await httpClient.get<PartnerQuickSearchDto[]>('/api/partners/quick-search', { params })).data,

  createPartner: async (payload: CreatePartnerRequest) =>
    (await httpClient.post<PartnerDto>('/api/partners', payload)).data,

  updatePartner: async (id: string, payload: UpdatePartnerRequest) =>
    (await httpClient.put<PartnerDto>(`/api/partners/${id}`, payload)).data,

  deletePartner: async (id: string) =>
    (await httpClient.delete<{ softDeleted: boolean; message: string }>(`/api/partners/${id}`)).data,

  setPartnerOpeningDebt: async (id: string, payload: { debtType: DebtType; amount: number; notes?: string | null }) =>
    (await httpClient.post<PartnerDto>(`/api/partners/${id}/opening-balance`, payload)).data,

  exportPartnersExcel: async (params?: { partnerType?: PartnerType | null; search?: string; hasDebt?: boolean; isActive?: boolean | null }) => {
    const res = await httpClient.get<Blob>('/api/partners/export', { params, responseType: 'blob' });
    saveBlobAsFile(res.data, `FinDesk_DoiTac_${getVietnamDateYmd()}.xlsx`);
  },

  // Cashbook
  getCashVouchers: async (params?: {
    fromDate?: string;
    toDate?: string;
    voucherType?: VoucherType;
    category?: VoucherCategory;
    paymentMethod?: PaymentMethod;
    status?: InvoiceStatus;
    search?: string;
    page?: number;
    pageSize?: number;
  }) => (await httpClient.get<CashVoucherListResponse>('/api/cash-vouchers', { params })).data,

  getCashVoucherById: async (id: string) =>
    (await httpClient.get<CashVoucherDto>(`/api/cash-vouchers/${id}`)).data,

  getPartnerOpenInvoices: async (partnerId: string, debtType: DebtType) =>
    (
      await httpClient.get<PartnerOpenDebtResponse>(
        `/api/cash-vouchers/open-invoices/${partnerId}`,
        { params: { debtType } },
      )
    ).data,

  exportCashbookExcel: async (params?: {
    fromDate?: string;
    toDate?: string;
    voucherType?: VoucherType;
    category?: VoucherCategory;
    paymentMethod?: PaymentMethod;
    status?: InvoiceStatus;
    search?: string;
  }) => {
    const res = await httpClient.get<Blob>('/api/cash-vouchers/export', {
      params,
      responseType: 'blob',
    });
    saveBlobAsFile(res.data, `FinDesk_SoQuy_${getVietnamDateYmd()}.xlsx`);
  },

  createCashVoucher: async (payload: CreateCashVoucherRequest) =>
    (await httpClient.post<CashVoucherDto>('/api/cash-vouchers', payload)).data,

  cancelCashVoucher: async (id: string, cancelReason: string) =>
    (await httpClient.post<CashVoucherDto>(`/api/cash-vouchers/${id}/cancel`, { cancelReason })).data,

  deleteCashVoucher: async (id: string) => {
    await httpClient.delete(`/api/cash-vouchers/${id}`);
  },

  // Users & Settings
  getUsers: async () => (await httpClient.get<UserDto[]>('/api/users')).data,

  getRoles: async () => (await httpClient.get<RoleDto[]>('/api/roles')).data,

  createUser: async (payload: CreateUserRequest) =>
    (await httpClient.post<UserDto>('/api/users', payload)).data,

  updateUser: async (id: string, payload: UpdateUserRequest) =>
    (await httpClient.put<UserDto>(`/api/users/${id}`, payload)).data,

  resetUserPassword: async (
    id: string,
    newPassword: string,
    requireChangeOnNextLogin = true,
  ) => {
    await httpClient.post(`/api/users/${id}/reset-password`, {
      newPassword,
      requireChangeOnNextLogin,
    });
  },

  issueUserResetCode: async (id: string) =>
    (await httpClient.post<IssueResetCodeResponse>(`/api/users/${id}/reset-code`)).data,

  getPasswordResetRequests: async (includeClosed = false) =>
    (
      await httpClient.get<PasswordResetRequestDto[]>('/api/users/password-reset-requests', {
        params: { includeClosed },
      })
    ).data,

  issueResetCodeForRequest: async (requestId: string, userId: string) =>
    (
      await httpClient.post<IssueResetCodeResponse>(
        `/api/users/password-reset-requests/${requestId}/issue-code`,
        null,
        { params: { userId } },
      )
    ).data,

  rejectPasswordResetRequest: async (requestId: string, reason?: string | null) => {
    await httpClient.post(`/api/users/password-reset-requests/${requestId}/reject`, {
      reason: reason || null,
    });
  },

  getSystemSettings: async () =>
    (await httpClient.get<SystemSettingDto[]>('/api/system-settings')).data,

  upsertSystemSetting: async (
    key: string,
    payload: { value: string; dataType?: string; description?: string },
  ) => (await httpClient.put<SystemSettingDto>(`/api/system-settings/${encodeURIComponent(key)}`, payload)).data,

  getOnlineLanClients: async () =>
    (await httpClient.get<LanClientsResponse>('/api/lan/clients')).data,

  // Purchase Invoices
  getPurchaseInvoices: async (params?: {
    fromDate?: string;
    toDate?: string;
    supplierId?: string;
    status?: InvoiceStatus;
    search?: string;
    page?: number;
    pageSize?: number;
  }) => (await httpClient.get<PurchaseInvoiceListResponse>('/api/purchase-invoices', { params })).data,

  getPurchaseInvoiceById: async (id: string) =>
    (await httpClient.get<PurchaseInvoiceDetailDto>(`/api/purchase-invoices/${id}`)).data,

  createPurchaseDraft: async (payload: SavePurchaseInvoiceRequest) =>
    (await httpClient.post<PurchaseInvoiceDetailDto>('/api/purchase-invoices', payload)).data,

  updatePurchaseDraft: async (id: string, payload: SavePurchaseInvoiceRequest) =>
    (await httpClient.put<PurchaseInvoiceDetailDto>(`/api/purchase-invoices/${id}`, payload)).data,

  deletePurchaseDraft: async (id: string) => {
    await httpClient.delete(`/api/purchase-invoices/${id}`);
  },

  deletePurchaseInvoice: async (id: string) => {
    await httpClient.delete(`/api/purchase-invoices/${id}`);
  },

  completePurchaseInvoice: async (id: string, payload?: CompletePurchaseInvoiceRequest) =>
    (await httpClient.post<PurchaseInvoiceDetailDto>(`/api/purchase-invoices/${id}/complete`, payload ?? {})).data,

  createAndCompletePurchaseInvoice: async (payload: SavePurchaseInvoiceRequest) =>
    (await httpClient.post<PurchaseInvoiceDetailDto>('/api/purchase-invoices/complete', payload)).data,

  updateAndCompletePurchaseInvoice: async (id: string, payload: SavePurchaseInvoiceRequest) =>
    (await httpClient.post<PurchaseInvoiceDetailDto>(`/api/purchase-invoices/${id}/save-and-complete`, payload)).data,

  cancelPurchaseInvoice: async (id: string, cancelReason: string) =>
    (await httpClient.post<PurchaseInvoiceDetailDto>(`/api/purchase-invoices/${id}/cancel`, { cancelReason })).data,

  // Purchase Returns
  getPurchaseReturns: async (params?: {
    fromDate?: string;
    toDate?: string;
    supplierId?: string;
    purchaseInvoiceId?: string;
    search?: string;
    page?: number;
    pageSize?: number;
  }) => (await httpClient.get<PurchaseReturnListResponse>('/api/purchase-returns', { params })).data,

  getPurchaseReturnById: async (id: string) =>
    (await httpClient.get<PurchaseReturnDetailDto>(`/api/purchase-returns/${id}`)).data,

  getReturnableFromPurchase: async (purchaseInvoiceId: string) =>
    (await httpClient.get<ReturnablePurchaseInfoDto>(`/api/purchase-returns/from-purchase/${purchaseInvoiceId}`)).data,

  createPurchaseReturn: async (payload: CreatePurchaseReturnRequest) =>
    (await httpClient.post<PurchaseReturnDetailDto>('/api/purchase-returns', payload)).data,

  deletePurchaseReturn: async (id: string) => {
    await httpClient.delete(`/api/purchase-returns/${id}`);
  },

  // Sales Invoices (POS & Danh sách)
  getSalesInvoices: async (params?: {
    fromDate?: string;
    toDate?: string;
    customerId?: string;
    status?: InvoiceStatus;
    search?: string;
    page?: number;
    pageSize?: number;
  }) => (await httpClient.get<SalesInvoiceListResponse>('/api/sales-invoices', { params })).data,

  getSalesInvoiceById: async (id: string) =>
    (await httpClient.get<SalesInvoiceDetailDto>(`/api/sales-invoices/${id}`)).data,

  createSalesDraft: async (payload: SaveSalesInvoiceRequest) =>
    (await httpClient.post<SalesInvoiceDetailDto>('/api/sales-invoices', payload)).data,

  updateSalesDraft: async (id: string, payload: SaveSalesInvoiceRequest) =>
    (await httpClient.put<SalesInvoiceDetailDto>(`/api/sales-invoices/${id}`, payload)).data,

  deleteSalesDraft: async (id: string) => {
    await httpClient.delete(`/api/sales-invoices/${id}`);
  },

  deleteSalesInvoice: async (id: string) => {
    await httpClient.delete(`/api/sales-invoices/${id}`);
  },

  completeSalesInvoice: async (id: string, payload?: CompleteSalesInvoiceRequest) =>
    (await httpClient.post<SalesInvoiceDetailDto>(`/api/sales-invoices/${id}/complete`, payload ?? {})).data,

  createAndCompleteSalesInvoice: async (payload: SaveSalesInvoiceRequest) =>
    (await httpClient.post<SalesInvoiceDetailDto>('/api/sales-invoices/complete', payload)).data,

  updateAndCompleteSalesInvoice: async (id: string, payload: SaveSalesInvoiceRequest) =>
    (await httpClient.post<SalesInvoiceDetailDto>(`/api/sales-invoices/${id}/save-and-complete`, payload)).data,

  cancelSalesInvoice: async (id: string, cancelReason: string) =>
    (await httpClient.post<SalesInvoiceDetailDto>(`/api/sales-invoices/${id}/cancel`, { cancelReason })).data,

  updateSalesInvoiceCustomerInfo: async (
    id: string,
    payload: UpdateSalesInvoiceCustomerInfoRequest,
  ) =>
    (await httpClient.patch<SalesInvoiceDetailDto>(`/api/sales-invoices/${id}/customer-info`, payload)).data,

  // Sales Returns (Khách trả hàng bán)
  getSalesReturns: async (params?: {
    fromDate?: string;
    toDate?: string;
    customerId?: string;
    salesInvoiceId?: string;
    search?: string;
    page?: number;
    pageSize?: number;
  }) => (await httpClient.get<SalesReturnListResponse>('/api/sales-returns', { params })).data,

  getSalesReturnById: async (id: string) =>
    (await httpClient.get<SalesReturnDetailDto>(`/api/sales-returns/${id}`)).data,

  getReturnableFromSales: async (salesInvoiceId: string) =>
    (await httpClient.get<ReturnableSalesInfoDto>(`/api/sales-returns/from-sales/${salesInvoiceId}`)).data,

  createSalesReturn: async (payload: CreateSalesReturnRequest) =>
    (await httpClient.post<SalesReturnDetailDto>('/api/sales-returns', payload)).data,

  deleteSalesReturn: async (id: string) => {
    await httpClient.delete(`/api/sales-returns/${id}`);
  },

  // Reports (Công nợ & Xuất-Nhập-Tồn / Thẻ kho)
  getDebtSummaryReport: async (params?: {
    debtType?: DebtType;
    fromDate?: string;
    toDate?: string;
    onlyWithBalance?: boolean;
    search?: string;
  }) => (await httpClient.get<DebtSummaryReportResponse>('/api/reports/debt/summary', { params })).data,

  getPartnerDebtLedger: async (
    partnerId: string,
    params?: { debtType?: DebtType; fromDate?: string; toDate?: string },
  ) =>
    (
      await httpClient.get<PartnerDebtLedgerResponse>(`/api/reports/debt/ledger/${partnerId}`, {
        params,
      })
    ).data,

  exportDebtSummaryExcel: async (params?: {
    debtType?: DebtType;
    fromDate?: string;
    toDate?: string;
    onlyWithBalance?: boolean;
    search?: string;
  }) => {
    const res = await httpClient.get<Blob>('/api/reports/debt/export', {
      params,
      responseType: 'blob',
    });
    saveBlobAsFile(res.data, `FinDesk_CongNo_${getVietnamDateYmd()}.xlsx`);
  },

  exportPartnerLedgerExcel: async (
    partnerId: string,
    params?: { debtType?: DebtType; fromDate?: string; toDate?: string },
  ) => {
    const res = await httpClient.get<Blob>(`/api/reports/debt/ledger/${partnerId}/export`, {
      params,
      responseType: 'blob',
    });
    saveBlobAsFile(
      res.data,
      `FinDesk_DoiChieuCongNo_${getVietnamDateYmd()}.xlsx`,
    );
  },

  getInventorySummaryReport: async (params?: {
    fromDate?: string;
    toDate?: string;
    categoryId?: string;
    productId?: string;
    search?: string;
    onlyWithActivity?: boolean;
  }) =>
    (await httpClient.get<InventorySummaryReportResponse>('/api/reports/inventory/summary', { params }))
      .data,

  getProductStockCard: async (
    productId: string,
    params?: { fromDate?: string; toDate?: string },
  ) =>
    (
      await httpClient.get<ProductStockCardResponse>(`/api/reports/inventory/stock-card/${productId}`, {
        params,
      })
    ).data,

  exportInventorySummaryExcel: async (params?: {
    fromDate?: string;
    toDate?: string;
    categoryId?: string;
    productId?: string;
    search?: string;
    onlyWithActivity?: boolean;
  }) => {
    const res = await httpClient.get<Blob>('/api/reports/inventory/export', {
      params,
      responseType: 'blob',
    });
    saveBlobAsFile(res.data, `FinDesk_XuatNhapTon_${getVietnamDateYmd()}.xlsx`);
  },

  exportProductStockCardExcel: async (
    productId: string,
    params?: { fromDate?: string; toDate?: string },
  ) => {
    const res = await httpClient.get<Blob>(
      `/api/reports/inventory/stock-card/${productId}/export`,
      { params, responseType: 'blob' },
    );
    saveBlobAsFile(res.data, `FinDesk_TheKho_${getVietnamDateYmd()}.xlsx`);
  },

  getProfitReport: async (params?: {
    dimension?: ProfitReportDimension;
    granularity?: ProfitTimeGranularity;
    groupProductsByCategory?: boolean;
    fromDate?: string;
    toDate?: string;
    categoryId?: string;
    customerId?: string;
    search?: string;
  }) =>
    (await httpClient.get<ProfitReportResponse>('/api/reports/profit', { params })).data,

  exportProfitWorkbook: async (params?: {
    granularity?: ProfitTimeGranularity;
    groupProductsByCategory?: boolean;
    fromDate?: string;
    toDate?: string;
    categoryId?: string;
    customerId?: string;
    search?: string;
  }) => {
    const res = await httpClient.get<Blob>('/api/reports/profit/export', {
      params,
      responseType: 'blob',
    });
    saveBlobAsFile(
      res.data,
      `FinDesk_BaoCaoLoiNhuan_${getVietnamDateYmd()}.xlsx`,
    );
  },

  getOverviewDashboard: async (trendDays = 7) =>
    (
      await httpClient.get<OverviewDashboardResponse>('/api/reports/overview', {
        params: { trendDays },
      })
    ).data,

  getPeriodLockStatus: async () =>
    (await httpClient.get<PeriodLockStatusDto>('/api/period-locks')).data,

  lockPeriod: async (payload: { lockDate: string; notes?: string | null }) =>
    (await httpClient.post<PeriodLockDto>('/api/period-locks/lock', payload)).data,

  unlockPeriod: async (reason: string) =>
    (await httpClient.post<PeriodLockDto>('/api/period-locks/unlock', { reason })).data,

  getAuditLogs: async (params?: {
    fromDate?: string;
    toDate?: string;
    userName?: string;
    machineName?: string;
    entityName?: string;
    action?: string;
    search?: string;
    page?: number;
    pageSize?: number;
  }) => (await httpClient.get<AuditLogListResponse>('/api/audit-logs', { params })).data,

  getAuditArchiveStatus: async () =>
    (await httpClient.get<AuditLogArchiveStatusResponse>('/api/audit-logs/archive/status')).data,

  updateAuditArchiveSettings: async (payload: UpdateAuditArchiveSettingsRequest) =>
    (await httpClient.put<AuditArchiveSettingsDto>('/api/audit-logs/archive/settings', payload)).data,

  runAuditArchive: async (overrideRetentionDays?: number) =>
    (
      await httpClient.post<AuditArchiveExecutionResultDto>(
        '/api/audit-logs/archive/run',
        overrideRetentionDays ? { overrideRetentionDays } : {},
      )
    ).data,

  previewAuditArchive: async (fileName: string, search?: string, limit = 200) =>
    (
      await httpClient.get<AuditArchivePreviewResponse>(
        `/api/audit-logs/archive/${encodeURIComponent(fileName)}/preview`,
        { params: { search: search || undefined, limit } },
      )
    ).data,

  downloadAuditArchive: async (fileName: string) => {
    const res = await httpClient.get<Blob>(
      `/api/audit-logs/archive/${encodeURIComponent(fileName)}/download`,
      { responseType: 'blob' },
    );
    saveBlobAsFile(res.data, fileName);
  },

  getBackupStatus: async () =>
    (await httpClient.get<BackupStatusResponse>('/api/backups/status')).data,

  updateBackupSettings: async (payload: UpdateBackupSettingsRequest) =>
    (await httpClient.put<BackupSettingsDto>('/api/backups/settings', payload)).data,

  runManualBackup: async () =>
    (
      await httpClient.post<BackupExecutionResultDto>(
        '/api/backups/run',
        {},
        { timeout: 600000 },
      )
    ).data,

  restoreBackup: async (fileName: string) =>
    (
      await httpClient.post<RestoreExecutionResultDto>(
        '/api/backups/restore',
        { fileName },
        { timeout: 600000 },
      )
    ).data,

  downloadBackupZip: async (fileName: string) => {
    const res = await httpClient.get<Blob>(
      `/api/backups/${encodeURIComponent(fileName)}/download`,
      { responseType: 'blob', timeout: 600000 },
    );
    saveBlobAsFile(res.data, fileName);
  },

  // Stocktakes (Kiểm kê / Điều chỉnh kho)
  getStocktakes: async (params?: {
    fromDate?: string;
    toDate?: string;
    status?: InvoiceStatus;
    search?: string;
    page?: number;
    pageSize?: number;
  }) => (await httpClient.get<StocktakeListResponse>('/api/stocktakes', { params })).data,

  getStocktakeById: async (id: string) =>
    (await httpClient.get<StocktakeDetailDto>(`/api/stocktakes/${id}`)).data,

  createStocktakeDraft: async (payload: SaveStocktakeRequest) =>
    (await httpClient.post<StocktakeDetailDto>('/api/stocktakes', payload)).data,

  updateStocktakeDraft: async (id: string, payload: SaveStocktakeRequest) =>
    (await httpClient.put<StocktakeDetailDto>(`/api/stocktakes/${id}`, payload)).data,

  deleteStocktake: async (id: string) => {
    await httpClient.delete(`/api/stocktakes/${id}`);
  },

  completeStocktake: async (id: string) =>
    (await httpClient.post<StocktakeDetailDto>(`/api/stocktakes/${id}/complete`, {})).data,

  createAndCompleteStocktake: async (payload: SaveStocktakeRequest) =>
    (await httpClient.post<StocktakeDetailDto>('/api/stocktakes/complete', payload)).data,

  updateAndCompleteStocktake: async (id: string, payload: SaveStocktakeRequest) =>
    (await httpClient.post<StocktakeDetailDto>(`/api/stocktakes/${id}/save-and-complete`, payload)).data,

  cancelStocktake: async (id: string, cancelReason: string) =>
    (await httpClient.post<StocktakeDetailDto>(`/api/stocktakes/${id}/cancel`, { cancelReason })).data,

  previewStocktakeState: async (payload: StocktakePreviewStateRequest) =>
    (await httpClient.post<StocktakePreviewStateItemDto[]>('/api/stocktakes/preview-state', payload)).data,

  // Online Updates
  getAppVersion: async () =>
    (await httpClient.get<AppVersionInfoDto>('/api/updates/version')).data,

  getUpdateProgress: async () =>
    (await httpClient.get<UpdateProgressDto>('/api/updates/progress', { timeout: 5000 })).data,

  checkForUpdates: async () =>
    (await httpClient.get<UpdateCheckResultDto>('/api/updates/check', { timeout: 30000 })).data,

  downloadUpdate: async (includeClient = true) =>
    (
      await httpClient.post<UpdateDownloadResultDto>(
        '/api/updates/download',
        { includeClient },
        { timeout: 1800000 },
      )
    ).data,

  applyServerUpdate: async (skipBackup = false) =>
    (
      await httpClient.post<UpdateApplyResultDto>(
        '/api/updates/apply-server',
        { skipBackup },
        { timeout: 600000 },
      )
    ).data,
};
