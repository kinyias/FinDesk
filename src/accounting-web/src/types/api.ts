export type UserRoleName = 'Admin' | 'Accountant' | 'SalesStaff';

export interface CurrentUserDto {
  id: string;
  username: string;
  fullName: string;
  email: string | null;
  phone: string | null;
  role: UserRoleName | string;
  canViewCostAndProfit: boolean;
  isActive: boolean;
  lastLoginAt: string | null;
  mustChangePassword?: boolean;
}

export interface AuthResponse {
  accessToken: string;
  refreshToken: string;
  expiresAt: string;
  user: CurrentUserDto;
}

export interface LoginRequest {
  username: string;
  password: string;
}

export interface ChangePasswordRequest {
  currentPassword: string;
  newPassword: string;
}

export interface ForgotPasswordRequest {
  username: string;
  note?: string | null;
}

export interface ForgotPasswordResponse {
  message: string;
}

export interface ResetPasswordWithCodeRequest {
  username: string;
  resetCode: string;
  newPassword: string;
}

export interface RoleDto {
  id: string;
  name: string;
  roleCode: string;
  description: string | null;
  canViewCostAndProfit: boolean;
}

export interface UserDto {
  id: string;
  username: string;
  fullName: string;
  email: string | null;
  phone: string | null;
  roleId: string;
  roleName: string;
  canViewCostAndProfit: boolean;
  isActive: boolean;
  lastLoginAt: string | null;
  createdAt: string;
  mustChangePassword?: boolean;
}

export interface IssueResetCodeResponse {
  requestId: string;
  userId: string;
  username: string;
  fullName: string;
  resetCode: string;
  expiresAt: string;
}

export interface PasswordResetRequestDto {
  id: string;
  userId: string;
  username: string;
  fullName: string;
  roleName: string;
  status: 'Pending' | 'CodeIssued' | 'Completed' | 'Rejected' | 'Revoked' | string;
  requestNote: string | null;
  requestedByIp: string | null;
  requestedByMachine: string | null;
  requestedAt: string;
  issuedByUserName: string | null;
  issuedAt: string | null;
  expiresAt: string | null;
  completedAt: string | null;
  rejectionReason: string | null;
}

export interface CreateUserRequest {
  username: string;
  password: string;
  fullName: string;
  email?: string | null;
  phone?: string | null;
  roleId: string;
  isActive: boolean;
}

export interface UpdateUserRequest {
  fullName: string;
  email?: string | null;
  phone?: string | null;
  roleId: string;
  isActive: boolean;
}

export interface SystemSettingDto {
  id: string;
  key: string;
  value: string;
  dataType: string;
  description: string | null;
  updatedAt: string;
  updatedBy: string;
}

export interface CategoryDto {
  id: string;
  name: string;
  parentId: string | null;
  parentName: string | null;
  description: string | null;
  sortOrder: number;
  isActive: boolean;
  productCount: number;
}

export interface CategoryTreeNodeDto {
  id: string;
  name: string;
  parentId: string | null;
  description: string | null;
  sortOrder: number;
  isActive: boolean;
  productCount: number;
  children: CategoryTreeNodeDto[];
}

export interface UnitDto {
  id: string;
  name: string;
  description: string | null;
  isActive: boolean;
  productCount: number;
}

export interface ProductSummaryDto {
  id: string;
  sku: string;
  barcode: string | null;
  name: string;
  categoryId: string | null;
  categoryName: string | null;
  unitId: string;
  unitName: string;
  defaultSalePrice: number;
  currentAvgCost?: number;
  currentStock: number;
  minStock: number;
  specification: string | null;
  isActive: boolean;
  notes?: string | null;
}

export interface ProductQuickSearchDto {
  id: string;
  sku: string;
  barcode: string | null;
  name: string;
  unitName: string;
  defaultSalePrice: number;
  currentAvgCost?: number;
  currentStock: number;
  specification: string | null;
}

export interface PagedProductListResponse {
  totalCount: number;
  page: number;
  pageSize: number;
  items: ProductSummaryDto[];
}

export interface CreateProductRequest {
  sku?: string | null;
  barcode?: string | null;
  name: string;
  categoryId?: string | null;
  unitId: string;
  defaultSalePrice: number;
  minStock: number;
  specification?: string | null;
  notes?: string | null;
  openingStock?: number;
  openingCost?: number;
}

export interface UpdateProductRequest {
  sku: string;
  barcode?: string | null;
  name: string;
  categoryId?: string | null;
  unitId: string;
  defaultSalePrice: number;
  minStock: number;
  specification?: string | null;
  notes?: string | null;
  isActive: boolean;
}

export interface ProductImportRowPreviewDto {
  rowNumber: number;
  sku: string | null;
  barcode: string | null;
  name: string;
  categoryName: string | null;
  unitName: string;
  defaultSalePrice: number;
  openingCost: number;
  openingStock: number;
  minStock: number;
  specification: string | null;
  notes: string | null;
  isValid: boolean;
  errorMessage: string | null;
}

export interface ProductImportPreviewResponse {
  totalRows: number;
  validCount: number;
  errorCount: number;
  rows: ProductImportRowPreviewDto[];
}

export interface ProductImportConfirmResponse {
  importedCount: number;
  createdCategoriesCount: number;
  createdUnitsCount: number;
  elapsedMilliseconds: number;
}

export type PartnerType = 'Customer' | 'Supplier' | 'Both';
export type DebtType = 'Receivable' | 'Payable';

export interface PartnerDto {
  id: string;
  code: string;
  name: string;
  partnerType: PartnerType;
  partnerTypeLabel: string;
  phone: string | null;
  address: string | null;
  taxCode: string | null;
  email: string | null;
  notes: string | null;
  currentReceivable: number;
  currentPayable?: number | null;
  isActive: boolean;
  createdAt: string;
}

export interface PagedPartnerListResponse {
  totalCount: number;
  page: number;
  pageSize: number;
  items: PartnerDto[];
}

export interface PartnerQuickSearchDto {
  id: string;
  code: string;
  name: string;
  partnerType: PartnerType;
  phone: string | null;
  currentReceivable: number;
  currentPayable?: number | null;
}

export interface CreatePartnerRequest {
  code?: string | null;
  name: string;
  partnerType: PartnerType;
  phone?: string | null;
  address?: string | null;
  taxCode?: string | null;
  email?: string | null;
  notes?: string | null;
  openingReceivable?: number;
  openingPayable?: number;
}

export interface UpdatePartnerRequest {
  code: string;
  name: string;
  partnerType: PartnerType;
  phone?: string | null;
  address?: string | null;
  taxCode?: string | null;
  email?: string | null;
  notes?: string | null;
  isActive: boolean;
}

export type VoucherType = 'Receipt' | 'Payment';
export type VoucherCategory =
  | 'CustomerDebtCollection'
  | 'SupplierDebtPayment'
  | 'OperatingExpense'
  | 'OtherIncome'
  | 'OtherExpense'
  | 'SalesRefund'
  | 'PurchaseRefund';
export type PaymentMethod = 'Cash' | 'BankTransfer';
export type InvoiceStatus = 'Draft' | 'Completed' | 'Cancelled';

export interface CashVoucherAllocationDto {
  id: string;
  invoiceId: string;
  invoiceCode: string;
  invoiceType: string;
  allocatedAmount: number;
}

export interface CashVoucherDto {
  id: string;
  code: string;
  voucherType: VoucherType;
  voucherTypeLabel: string;
  category: VoucherCategory;
  categoryLabel: string;
  partnerId: string | null;
  partnerCode: string | null;
  partnerName: string | null;
  referenceInvoiceId: string | null;
  referenceInvoiceCode: string | null;
  amount: number;
  paymentMethod: PaymentMethod;
  paymentMethodLabel: string;
  voucherDate: string;
  description: string | null;
  status: InvoiceStatus;
  cancelReason: string | null;
  cancelledAt: string | null;
  cancelledBy: string | null;
  createdAt: string;
  createdBy: string;
  allocations: CashVoucherAllocationDto[];
}

export interface CashVoucherListResponse {
  openingBalance: number;
  totalReceipt: number;
  totalPayment: number;
  netCashFlow: number;
  closingBalance: number;
  receiptCount: number;
  paymentCount: number;
  items: CashVoucherDto[];
  totalCount?: number;
  page?: number;
  pageSize?: number;
}

export interface OpenDebtInvoiceDto {
  invoiceId: string;
  code: string;
  invoiceType: string;
  invoiceDate: string;
  totalAmount: number;
  paidAmount: number;
  remainingAmount: number;
  returnCreditAmount?: number;
}

export interface PartnerOpenDebtResponse {
  partnerId: string;
  partnerCode: string;
  partnerName: string;
  debtType: DebtType;
  currentPartnerDebt: number;
  openInvoices: OpenDebtInvoiceDto[];
}

export interface CashVoucherInvoiceAllocationInput {
  invoiceId: string;
  allocatedAmount: number;
}

export interface CreateCashVoucherRequest {
  voucherType: VoucherType;
  category: VoucherCategory;
  partnerId?: string | null;
  amount: number;
  paymentMethod: PaymentMethod;
  voucherDate: string;
  description?: string | null;
  autoAllocateFifo?: boolean;
  invoiceAllocations?: CashVoucherInvoiceAllocationInput[] | null;
}

export interface ConnectedClientDto {
  connectionId: string;
  userId: string | null;
  userName: string;
  fullName: string;
  role: string;
  machineName: string;
  ipAddress: string;
  connectedAtUtc: string;
}

export interface LanClientsResponse {
  serverMachineName: string;
  serverLanIps: string[];
  clientCount: number;
  clients: ConnectedClientDto[];
}

export interface HealthResponse {
  status: string;
  service: string;
  timestampUtc: string;
  machineName: string;
}

export interface PurchaseInvoiceSummaryDto {
  id: string;
  code: string;
  supplierId: string;
  supplierCode: string;
  supplierName: string;
  invoiceDate: string;
  itemCount: number;
  totalQuantity: number;
  subTotal?: number | null;
  discount?: number | null;
  extraCost?: number | null;
  totalAmount?: number | null;
  paidAmount?: number | null;
  status: InvoiceStatus;
  notes: string | null;
  cancelReason: string | null;
  createdAt: string;
  createdBy: string;
}

export interface PurchaseInvoiceListResponse {
  totalCount: number;
  page: number;
  pageSize: number;
  items: PurchaseInvoiceSummaryDto[];
}

export interface PurchaseInvoiceItemDto {
  id: string;
  productId: string;
  productSku: string;
  productName: string;
  unitName: string;
  quantity: number;
  unitPrice?: number | null;
  discountAmount?: number | null;
  allocatedCost?: number | null;
  netUnitCost?: number | null;
  totalLineAmount?: number | null;
  notes: string | null;
}

export interface PurchaseInvoicePaymentVoucherDto {
  id: string;
  code: string;
  voucherType: VoucherType;
  paymentMethod: PaymentMethod;
  paymentMethodLabel: string;
  amount?: number | null;
  voucherDate: string;
  status: InvoiceStatus;
  description: string | null;
}

export interface PurchaseInvoiceDetailDto {
  id: string;
  code: string;
  supplierId: string;
  supplierCode: string;
  supplierName: string;
  supplierCurrentPayable?: number | null;
  invoiceDate: string;
  subTotal?: number | null;
  discount?: number | null;
  extraCost?: number | null;
  totalAmount?: number | null;
  paidAmount?: number | null;
  status: InvoiceStatus;
  notes: string | null;
  cancelReason: string | null;
  cancelledAt: string | null;
  cancelledBy: string | null;
  createdAt: string;
  createdBy: string;
  items: PurchaseInvoiceItemDto[];
  paymentVouchers: PurchaseInvoicePaymentVoucherDto[];
}

export interface SavePurchaseInvoiceItemRequest {
  productId: string;
  quantity: number;
  unitPrice: number;
  discountAmount: number;
  notes?: string | null;
}

export interface SavePurchaseInvoiceRequest {
  supplierId: string;
  invoiceDate: string;
  discount: number;
  extraCost: number;
  paidAmount: number;
  paymentMethod: PaymentMethod;
  notes?: string | null;
  items: SavePurchaseInvoiceItemRequest[];
}

export interface CompletePurchaseInvoiceRequest {
  paidAmount?: number | null;
  paymentMethod?: PaymentMethod | null;
  paymentDate?: string | null;
  notes?: string | null;
}

export interface PurchaseReturnSummaryDto {
  id: string;
  code: string;
  supplierId: string;
  supplierCode: string;
  supplierName: string;
  purchaseInvoiceId: string | null;
  purchaseInvoiceCode: string | null;
  returnDate: string;
  itemCount: number;
  totalQuantity: number;
  totalAmount?: number | null;
  refundedAmount?: number | null;
  status: InvoiceStatus;
  notes: string | null;
  createdAt: string;
  createdBy: string;
}

export interface PurchaseReturnListResponse {
  totalCount: number;
  page: number;
  pageSize: number;
  items: PurchaseReturnSummaryDto[];
}

export interface PurchaseReturnItemDto {
  id: string;
  productId: string;
  productSku: string;
  productName: string;
  unitName: string;
  purchaseInvoiceItemId: string | null;
  quantity: number;
  returnUnitCost?: number | null;
  totalLineAmount?: number | null;
  notes: string | null;
}

export interface PurchaseReturnDetailDto {
  id: string;
  code: string;
  supplierId: string;
  supplierCode: string;
  supplierName: string;
  purchaseInvoiceId: string | null;
  purchaseInvoiceCode: string | null;
  returnDate: string;
  totalAmount?: number | null;
  refundedAmount?: number | null;
  status: InvoiceStatus;
  notes: string | null;
  createdAt: string;
  createdBy: string;
  items: PurchaseReturnItemDto[];
  refundVouchers: PurchaseInvoicePaymentVoucherDto[];
}

export interface ReturnablePurchaseItemDto {
  purchaseInvoiceItemId: string;
  productId: string;
  productSku: string;
  productName: string;
  unitName: string;
  currentStock: number;
  purchasedQuantity: number;
  alreadyReturnedQuantity: number;
  remainingQuantity: number;
  netUnitCost?: number | null;
}

export interface ReturnablePurchaseInfoDto {
  purchaseInvoiceId: string;
  purchaseInvoiceCode: string;
  supplierId: string;
  supplierCode: string;
  supplierName: string;
  invoiceDate: string;
  supplierCurrentPayable?: number | null;
  items: ReturnablePurchaseItemDto[];
}

export interface CreatePurchaseReturnItemRequest {
  productId: string;
  purchaseInvoiceItemId?: string | null;
  quantity: number;
  returnUnitCost?: number | null;
  notes?: string | null;
}

export interface CreatePurchaseReturnRequest {
  supplierId: string;
  purchaseInvoiceId?: string | null;
  returnDate: string;
  refundedAmount: number;
  paymentMethod: PaymentMethod;
  notes?: string | null;
  items: CreatePurchaseReturnItemRequest[];
}

export interface ProductStockDto {
  productId: string;
  sku: string;
  name: string;
  currentStock: number;
}

export interface SalesInvoiceCreatedEventDto {
  id: string;
  code: string;
  customerName: string;
  totalAmount: number;
  invoiceDate: string;
  createdBy: string;
}

export interface SalesInvoiceSummaryDto {
  id: string;
  code: string;
  customerId: string;
  customerCode: string;
  customerName: string;
  customerPhone: string | null;
  invoiceDate: string;
  itemCount: number;
  totalQuantity: number;
  subTotal: number;
  discount: number;
  totalAmount: number;
  paidAmount: number;
  profit?: number | null;
  status: InvoiceStatus;
  notes: string | null;
  cancelReason: string | null;
  createdAt: string;
  createdBy: string;
  returnCreditAmount?: number;
}

export interface SalesInvoiceListResponse {
  totalCount: number;
  page: number;
  pageSize: number;
  items: SalesInvoiceSummaryDto[];
}

export interface SalesInvoiceItemDetailDto {
  id: string;
  productId: string;
  productSku: string;
  productName: string;
  unitName: string;
  specification: string | null;
  quantity: number;
  unitPrice: number;
  discountAmount: number;
  totalLineAmount: number;
  unitCostSnapshot?: number | null;
  profit?: number | null;
  notes: string | null;
  currentStock?: number;
}

export interface SalesInvoicePaymentVoucherDto {
  id: string;
  code: string;
  voucherType: VoucherType;
  paymentMethod: PaymentMethod;
  paymentMethodLabel: string;
  amount: number;
  voucherDate: string;
  status: InvoiceStatus;
  description: string | null;
}

export interface SalesInvoiceDetailDto {
  id: string;
  code: string;
  customerId: string;
  customerCode: string;
  customerName: string;
  customerPhone: string | null;
  invoiceDate: string;
  recipientName: string | null;
  deliveryPhone: string | null;
  deliveryAddress: string | null;
  subTotal: number;
  discount: number;
  totalAmount: number;
  paidAmount: number;
  oldDebt: number;
  newDebt: number;
  status: InvoiceStatus;
  profit?: number | null;
  notes: string | null;
  cancelReason: string | null;
  cancelledAt: string | null;
  cancelledBy: string | null;
  createdAt: string;
  createdBy: string;
  items: SalesInvoiceItemDetailDto[];
  paymentVouchers: SalesInvoicePaymentVoucherDto[];
  returnCreditAmount?: number;
  isLedgerPosted?: boolean;
}

export interface SaveSalesInvoiceItemRequest {
  productId: string;
  quantity: number;
  unitPrice: number;
  discountAmount?: number;
  notes?: string | null;
}

export interface SaveSalesInvoiceRequest {
  customerId: string;
  invoiceDate: string;
  recipientName?: string | null;
  deliveryPhone?: string | null;
  deliveryAddress?: string | null;
  discount?: number;
  paidAmount?: number;
  paymentMethod?: PaymentMethod;
  notes?: string | null;
  items: SaveSalesInvoiceItemRequest[];
}

export interface CompleteSalesInvoiceRequest {
  paidAmount?: number | null;
  paymentMethod?: PaymentMethod | null;
  paymentDate?: string | null;
  notes?: string | null;
}

export interface UpdateSalesInvoiceCustomerInfoRequest {
  customerId: string;
  recipientName?: string | null;
  deliveryPhone?: string | null;
  deliveryAddress?: string | null;
  reason?: string | null;
}

export interface SalesReturnSummaryDto {
  id: string;
  code: string;
  customerId: string;
  customerCode: string;
  customerName: string;
  salesInvoiceId: string;
  salesInvoiceCode: string;
  returnDate: string;
  itemCount: number;
  totalQuantity: number;
  totalAmount: number;
  refundedAmount: number;
  status: InvoiceStatus;
  notes: string | null;
  createdAt: string;
  createdBy: string;
}

export interface SalesReturnListResponse {
  totalCount: number;
  page: number;
  pageSize: number;
  items: SalesReturnSummaryDto[];
}

export interface SalesReturnItemDetailDto {
  id: string;
  productId: string;
  productSku: string;
  productName: string;
  unitName: string;
  salesInvoiceItemId: string | null;
  quantity: number;
  unitPrice: number;
  unitCostSnapshot?: number | null;
  totalLineAmount: number;
  notes: string | null;
}

export interface SalesReturnDetailDto {
  id: string;
  code: string;
  customerId: string;
  customerCode: string;
  customerName: string;
  salesInvoiceId: string;
  salesInvoiceCode: string;
  returnDate: string;
  totalAmount: number;
  refundedAmount: number;
  status: InvoiceStatus;
  notes: string | null;
  createdAt: string;
  createdBy: string;
  items: SalesReturnItemDetailDto[];
  refundVouchers: SalesInvoicePaymentVoucherDto[];
}

export interface ReturnableSalesItemDto {
  salesInvoiceItemId: string;
  productId: string;
  productSku: string;
  productName: string;
  unitName: string;
  currentStock: number;
  soldQuantity: number;
  alreadyReturnedQuantity: number;
  remainingQuantity: number;
  netReturnUnitPrice: number;
}

export interface ReturnableSalesInfoDto {
  salesInvoiceId: string;
  salesInvoiceCode: string;
  customerId: string;
  customerCode: string;
  customerName: string;
  invoiceDate: string;
  customerCurrentReceivable: number;
  items: ReturnableSalesItemDto[];
}

export interface CreateSalesReturnItemRequest {
  productId: string;
  salesInvoiceItemId?: string | null;
  quantity: number;
  notes?: string | null;
}

export interface CreateSalesReturnRequest {
  customerId: string;
  salesInvoiceId: string;
  returnDate: string;
  refundedAmount: number;
  paymentMethod: PaymentMethod;
  notes?: string | null;
  items: CreateSalesReturnItemRequest[];
}

export interface ApiProblemDetails {
  title?: string;
  detail?: string;
  status?: number;
  errorCode?: string;
  errors?: Record<string, string[]>;
}

export type DebtRefType =
  | 'SalesInvoice'
  | 'PurchaseInvoice'
  | 'CashVoucher'
  | 'CancelSalesInvoice'
  | 'CancelPurchaseInvoice'
  | 'SalesReturn'
  | 'PurchaseReturn'
  | 'OpeningBalance'
  | 'Adjustment';

export type InventoryRefType =
  | 'Purchase'
  | 'Sale'
  | 'CancelPurchase'
  | 'CancelSale'
  | 'PurchaseReturn'
  | 'SalesReturn'
  | 'Adjustment'
  | 'Stocktake';

export interface DebtSummaryRowDto {
  partnerId: string;
  partnerCode: string;
  partnerName: string;
  partnerTypeLabel: string;
  phone: string | null;
  openingDebt: number;
  periodIncrease: number;
  periodDecrease: number;
  closingDebt: number;
}

export interface DebtSummaryReportResponse {
  debtType: DebtType;
  fromDate: string;
  toDate: string;
  totalOpeningDebt: number;
  totalPeriodIncrease: number;
  totalPeriodDecrease: number;
  totalClosingDebt: number;
  isReconciled: boolean;
  items: DebtSummaryRowDto[];
}

export interface DebtLedgerInvoiceItemDto {
  id: string;
  productId: string;
  productSku: string;
  productName: string;
  unitName: string;
  specification: string | null;
  quantity: number;
  unitPrice: number;
  discountAmount: number;
  totalLineAmount: number;
  notes: string | null;
}

export interface DebtLedgerEntryDto {
  id: string;
  transactionDate: string;
  refType: DebtRefType;
  refTypeLabel: string;
  refId: string;
  refCode: string;
  increaseAmount: number;
  decreaseAmount: number;
  amountChange: number;
  runningBalance: number;
  notes: string | null;
  createdBy: string;
  invoiceDiscount?: number;
  invoiceExtraCost?: number;
  items?: DebtLedgerInvoiceItemDto[] | null;
}

export interface PartnerDebtLedgerResponse {
  partnerId: string;
  partnerCode: string;
  partnerName: string;
  phone: string | null;
  address: string | null;
  debtType: DebtType;
  fromDate: string;
  toDate: string;
  openingDebt: number;
  periodIncrease: number;
  periodDecrease: number;
  closingDebt: number;
  isReconciled: boolean;
  entries: DebtLedgerEntryDto[];
}

export interface InventorySummaryRowDto {
  productId: string;
  sku: string;
  productName: string;
  categoryName: string | null;
  unitName: string;
  openingQty: number;
  openingValue?: number | null;
  inQty: number;
  inValue?: number | null;
  outQty: number;
  outValue?: number | null;
  closingQty: number;
  closingValue?: number | null;
  currentAvgCost?: number | null;
}

export interface InventorySummaryReportResponse {
  fromDate: string;
  toDate: string;
  totalOpeningQty: number;
  totalOpeningValue?: number | null;
  totalInQty: number;
  totalInValue?: number | null;
  totalOutQty: number;
  totalOutValue?: number | null;
  totalClosingQty: number;
  totalClosingValue?: number | null;
  isReconciled: boolean;
  items: InventorySummaryRowDto[];
}

export interface StockCardEntryDto {
  id: string;
  transactionDate: string;
  refType: InventoryRefType;
  refTypeLabel: string;
  refId: string;
  refCode: string;
  inQty: number;
  outQty: number;
  qtyChange: number;
  unitCost?: number | null;
  totalCostChange?: number | null;
  balanceQtyAfter: number;
  avgCostAfter?: number | null;
  notes: string | null;
  createdBy: string;
}

export interface ProductStockCardResponse {
  productId: string;
  sku: string;
  productName: string;
  categoryName: string | null;
  unitName: string;
  fromDate: string;
  toDate: string;
  openingQty: number;
  openingValue?: number | null;
  inQty: number;
  inValue?: number | null;
  outQty: number;
  outValue?: number | null;
  closingQty: number;
  closingValue?: number | null;
  isReconciled: boolean;
  entries: StockCardEntryDto[];
}

export type ProfitReportDimension = 'Time' | 'Invoice' | 'Product' | 'Customer';
export type ProfitTimeGranularity = 'Day' | 'Month';

export interface ProfitKpiSummaryDto {
  invoiceCount: number;
  returnCount: number;
  grossSales: number;
  invoiceDiscount: number;
  returnsAmount: number;
  netRevenue: number;
  salesCogs: number;
  returnedCogs: number;
  netCogs: number;
  grossProfit: number;
  grossMarginPercent: number;
  operatingExpenses: number;
  netProfit: number;
}

export interface ProfitReportRowDto {
  key: string;
  label: string;
  subLabel: string | null;
  documentDate: string | null;
  documentCount: number;
  quantitySold: number;
  grossSales: number;
  invoiceDiscount: number;
  returnsAmount: number;
  netRevenue: number;
  salesCogs: number;
  returnedCogs: number;
  netCogs: number;
  grossProfit: number;
  grossMarginPercent: number;
  operatingExpenses: number;
  netProfit: number;
}

export interface ProfitReportResponse {
  dimension: ProfitReportDimension;
  granularity: ProfitTimeGranularity;
  groupProductsByCategory: boolean;
  fromDate: string;
  toDate: string;
  summary: ProfitKpiSummaryDto;
  items: ProfitReportRowDto[];
}

export interface OverviewDailyPointDto {
  dateKey: string;
  label: string;
  orderCount: number;
  revenue: number;
  grossProfit?: number | null;
}

export interface LowStockAlertDto {
  productId: string;
  sku: string;
  productName: string;
  unitName: string;
  currentStock: number;
  minStock: number;
  shortageQty: number;
}

export interface TopDebtCustomerDto {
  partnerId: string;
  code: string;
  name: string;
  phone: string | null;
  currentReceivable: number;
}

export interface TopSellingProductDto {
  productId: string;
  sku: string;
  productName: string;
  unitName: string;
  quantitySold: number;
  revenue: number;
}

export interface OverviewDashboardResponse {
  generatedAt: string;
  trendDays: number;
  todayOrderCount: number;
  todayRevenue: number;
  todayGrossProfit?: number | null;
  totalReceivables: number;
  totalPayables?: number | null;
  lowStockCount: number;
  dailyTrend: OverviewDailyPointDto[];
  lowStockProducts: LowStockAlertDto[];
  topDebtCustomers: TopDebtCustomerDto[];
  topSellingProducts: TopSellingProductDto[];
}

export interface PeriodLockDto {
  id: string;
  lockDate: string;
  notes: string | null;
  isActive: boolean;
  lockedByUserId: string;
  lockedByUserName: string;
  lockedAt: string;
  unlockedByUserId: string | null;
  unlockedAt: string | null;
  unlockReason: string | null;
}

export interface PeriodSnapshotInfoDto {
  lockDate: string;
  cutoffUtc: string;
  generatedAt: string;
  generatedBy: string;
  inventoryRowCount: number;
  debtRowCount: number;
  cashRowCount: number;
}

export interface PeriodLockStatusDto {
  currentLockDate: string | null;
  activeLock: PeriodLockDto | null;
  history: PeriodLockDto[];
  latestSnapshot?: PeriodSnapshotInfoDto | null;
}

export interface AuditLogDto {
  id: string;
  userId: string | null;
  userName: string;
  timestamp: string;
  machineName: string;
  entityName: string;
  entityLabel: string;
  entityId: string;
  action: string;
  actionLabel: string;
  beforeJson: string | null;
  afterJson: string | null;
}

export interface AuditLogListResponse {
  totalCount: number;
  page: number;
  pageSize: number;
  availableUsers: string[];
  availableMachines: string[];
  availableEntities: string[];
  items: AuditLogDto[];
}

export interface AuditArchiveSettingsDto {
  autoEnabled: boolean;
  retentionDays: number;
  archiveDir: string;
}

export interface UpdateAuditArchiveSettingsRequest {
  autoEnabled: boolean;
  retentionDays: number;
  archiveDir: string;
}

export interface AuditArchiveFileDto {
  fileName: string;
  sizeBytes: number;
  createdAt: string;
  recordCount: number;
  minTimestamp: string | null;
  maxTimestamp: string | null;
  sha256: string;
  hasSecondaryCopy: boolean;
}

export interface AuditLogArchiveStatusResponse {
  settings: AuditArchiveSettingsDto;
  totalAuditRows: number;
  eligibleRowsToArchive: number;
  oldestLogTimestamp: string | null;
  auditTableSizeBytes: number;
  databaseSizeBytes: number;
  diskFreeBytes: number | null;
  archives: AuditArchiveFileDto[];
}

export interface AuditArchiveExecutionResultDto {
  archived: boolean;
  archivedCount: number;
  fileName: string | null;
  sizeBytes: number;
  sha256: string | null;
  cutoffUtc: string;
  copiedToSecondary: boolean;
  message: string;
}

export interface AuditArchivePreviewResponse {
  fileName: string;
  totalMatchedInPreview: number;
  truncated: boolean;
  items: AuditLogDto[];
}

export interface BackupSettingsDto {
  autoEnabled: boolean;
  scheduleTime: string;
  pgBinPath: string;
  primaryDir: string;
  secondaryDir: string;
  retentionDays: number;
  resolvedPgDumpPath: string;
  resolvedPgRestorePath: string;
}

export interface UpdateBackupSettingsRequest {
  autoEnabled: boolean;
  scheduleTime: string;
  pgBinPath?: string | null;
  primaryDir: string;
  secondaryDir?: string | null;
  retentionDays: number;
}

export interface BackupFileDto {
  fileName: string;
  fullPath: string;
  sizeBytes: number;
  createdAt: string;
  triggerType: string;
  migrationId: string | null;
  databaseName: string | null;
  syncedToSecondary: boolean;
}

export interface BackupStatusResponse {
  settings: BackupSettingsDto;
  isRestoreInProgress: boolean;
  maintenanceMessage: string | null;
  lastBackupAt: string | null;
  backups: BackupFileDto[];
}

export interface BackupExecutionResultDto {
  success: boolean;
  backup: BackupFileDto;
  secondarySynced: boolean;
  prunedCount: number;
  message: string;
}

export interface RestoreExecutionResultDto {
  success: boolean;
  restoredFileName: string;
  restoredAt: string;
  migrationId: string | null;
  verifiedUsersCount: number;
  message: string;
}

export interface StocktakeSummaryDto {
  id: string;
  code: string;
  stocktakeDate: string;
  status: InvoiceStatus;
  itemCount: number;
  increaseItemCount: number;
  decreaseItemCount: number;
  matchedItemCount: number;
  totalIncreaseQty: number;
  totalDecreaseQty: number;
  totalIncreaseValue?: number | null;
  totalDecreaseValue?: number | null;
  netVarianceValue?: number | null;
  notes: string | null;
  createdAt: string;
  createdBy: string;
}

export interface StocktakeListResponse {
  totalCount: number;
  page: number;
  pageSize: number;
  items: StocktakeSummaryDto[];
}

export interface StocktakeItemDto {
  id: string;
  productId: string;
  productSku: string;
  productName: string;
  unitName: string;
  systemQty: number;
  actualQty: number;
  varianceQty: number;
  unitCost?: number | null;
  varianceValue?: number | null;
  notes: string | null;
}

export interface StocktakeDetailDto {
  id: string;
  code: string;
  stocktakeDate: string;
  status: InvoiceStatus;
  totalIncreaseQty: number;
  totalDecreaseQty: number;
  totalIncreaseValue?: number | null;
  totalDecreaseValue?: number | null;
  netVarianceValue?: number | null;
  notes: string | null;
  cancelReason: string | null;
  cancelledAt: string | null;
  cancelledBy: string | null;
  createdAt: string;
  createdBy: string;
  items: StocktakeItemDto[];
}

export interface SaveStocktakeItemRequest {
  productId: string;
  actualQty: number;
  unitCost?: number | null;
  notes?: string | null;
}

export interface SaveStocktakeRequest {
  stocktakeDate: string;
  notes?: string | null;
  items: SaveStocktakeItemRequest[];
}

export interface AdjustProductStockRequest {
  actualQty: number;
  unitCost?: number | null;
  transactionDate?: string | null;
  notes?: string | null;
}

export interface AdjustProductStockResult {
  product: ProductSummaryDto;
  stocktakeVoucher: StocktakeDetailDto;
  updatedStocks: ProductStockDto[];
}

export interface StocktakePreviewStateRequest {
  stocktakeDate: string;
  productIds: string[];
}

export interface StocktakePreviewStateItemDto {
  productId: string;
  systemQty: number;
  avgCost?: number | null;
}

export interface UpdateArtifactInfoDto {
  fileName: string;
  url: string;
  sha256: string;
  sizeBytes: number;
}

export interface ClientUpdateArtifactInfoDto {
  version: string;
  minRequiredVersion: string;
  fileName: string;
  url: string;
  sha256: string;
  sizeBytes: number;
}

export interface AppVersionInfoDto {
  serverVersion: string;
  manifestUrl: string;
  isServerInstallerCached: boolean;
  isClientInstallerCached: boolean;
  cachedVersion: string | null;
  cachedClientVersion: string | null;
  cachedMinClientVersion: string | null;
  cachedServerSha256: string | null;
  cachedClientSha256: string | null;
}

export interface UpdateCheckResultDto {
  currentVersion: string;
  latestVersion: string;
  hasUpdate: boolean;
  releasedAt: string | null;
  releaseNotes: string;
  server: UpdateArtifactInfoDto;
  client: ClientUpdateArtifactInfoDto | null;
  isServerCached: boolean;
  isClientCached: boolean;
  checkedAtUtc: string;
}

export interface UpdateDownloadResultDto {
  version: string;
  serverFileName: string;
  serverSha256: string;
  serverSizeBytes: number;
  clientDownloaded: boolean;
  clientFileName: string | null;
  clientSha256: string | null;
  clientSizeBytes: number | null;
  message: string;
}

export interface UpdateApplyResultDto {
  scheduled: boolean;
  backupFileName: string | null;
  installerPath: string;
  message: string;
}

export interface UpdateProgressDto {
  stage: 'Idle' | 'Downloading' | 'Verifying' | 'Downloaded' | 'BackingUp' | 'Installing' | 'Failed' | string;
  percent: number;
  bytesDownloaded: number;
  totalBytes: number;
  message: string;
  updatedAtUtc: string;
}
