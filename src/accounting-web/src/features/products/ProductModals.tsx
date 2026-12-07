import { useEffect, useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Alert,
  Button,
  DatePicker,
  Form,
  Input,
  InputNumber,
  Modal,
  Popconfirm,
  Select,
  Space,
  Steps,
  Switch,
  Table,
  Tabs,
  Tag,
  Tooltip,
  TreeSelect,
  Upload,
  message,
} from 'antd';
import type { UploadFile } from 'antd/es/upload/interface';
import {
  CheckCircleOutlined,
  DeleteOutlined,
  DownloadOutlined,
  InboxOutlined,
  PlusOutlined,
  RollbackOutlined,
} from '@ant-design/icons';
import dayjs, { type Dayjs } from 'dayjs';
import { apiEndpoints } from '../../api/endpoints';
import { getApiErrorMessage } from '../../api/httpClient';
import { CurrencyInput } from '../../components/CurrencyInput';
import type {
  CategoryDto,
  CategoryTreeNodeDto,
  CreateProductRequest,
  ProductImportConfirmResponse,
  ProductImportPreviewResponse,
  ProductImportRowPreviewDto,
  ProductSummaryDto,
  UnitDto,
  UpdateProductRequest,
} from '../../types/api';
import { formatQty, formatUnitPrice, formatVnd } from '../../utils/formatters';

interface TreeSelectOption {
  value: string;
  title: string;
  children?: TreeSelectOption[];
}

function mapCategoryTreeOptions(nodes: CategoryTreeNodeDto[]): TreeSelectOption[] {
  return nodes.map((n) => ({
    value: n.id,
    title: n.name,
    children: n.children.length > 0 ? mapCategoryTreeOptions(n.children) : undefined,
  }));
}

export interface ProductFormModalProps {
  open: boolean;
  editingProduct: ProductSummaryDto | null;
  categoryTree: CategoryTreeNodeDto[];
  units: UnitDto[];
  canViewCost: boolean;
  onClose: () => void;
}

export function ProductFormModal({
  open,
  editingProduct,
  categoryTree,
  units,
  canViewCost,
  onClose,
}: ProductFormModalProps) {
  const queryClient = useQueryClient();
  const [form] = Form.useForm();
  const isEditing = Boolean(editingProduct);

  useEffect(() => {
    if (!open) {
      return;
    }
    if (editingProduct) {
      form.setFieldsValue({
        sku: editingProduct.sku,
        barcode: editingProduct.barcode ?? '',
        name: editingProduct.name,
        categoryId: editingProduct.categoryId ?? undefined,
        unitId: editingProduct.unitId,
        defaultSalePrice: editingProduct.defaultSalePrice,
        minStock: editingProduct.minStock,
        specification: editingProduct.specification ?? '',
        notes: editingProduct.notes ?? '',
        isActive: editingProduct.isActive,
      });
    } else {
      form.resetFields();
      form.setFieldsValue({
        unitId: units[0]?.id,
        defaultSalePrice: 0,
        minStock: 0,
        openingStock: 0,
        openingCost: 0,
        isActive: true,
      });
    }
  }, [open, editingProduct, units, form]);

  const createMutation = useMutation({
    mutationFn: (payload: CreateProductRequest) => apiEndpoints.createProduct(payload),
    onSuccess: (created) => {
      void queryClient.invalidateQueries({ queryKey: ['products'] });
      void queryClient.invalidateQueries({ queryKey: ['products-quick-search'] });
      void queryClient.invalidateQueries({ queryKey: ['categories'] });
      void queryClient.invalidateQueries({ queryKey: ['inventory-summary-report'] });
      void queryClient.invalidateQueries({ queryKey: ['product-stock-card'] });
      message.success(`Đã tạo sản phẩm ${created.sku} — ${created.name}`);
      onClose();
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const updateMutation = useMutation({
    mutationFn: ({ id, payload }: { id: string; payload: UpdateProductRequest }) =>
      apiEndpoints.updateProduct(id, payload),
    onSuccess: (updated) => {
      void queryClient.invalidateQueries({ queryKey: ['products'] });
      void queryClient.invalidateQueries({ queryKey: ['products-quick-search'] });
      void queryClient.invalidateQueries({ queryKey: ['categories'] });
      void queryClient.invalidateQueries({ queryKey: ['inventory-summary-report'] });
      void queryClient.invalidateQueries({ queryKey: ['product-stock-card'] });
      message.success(`Đã cập nhật sản phẩm ${updated.sku}`);
      onClose();
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const handleSubmit = (values: Record<string, unknown>) => {
    if (editingProduct) {
      updateMutation.mutate({
        id: editingProduct.id,
        payload: {
          sku: String(values.sku ?? ''),
          barcode: (values.barcode as string) || null,
          name: String(values.name ?? ''),
          categoryId: (values.categoryId as string) || null,
          unitId: String(values.unitId),
          defaultSalePrice: Number(values.defaultSalePrice ?? 0),
          minStock: Number(values.minStock ?? 0),
          specification: (values.specification as string) || null,
          notes: (values.notes as string) || null,
          isActive: Boolean(values.isActive ?? true),
        },
      });
    } else {
      createMutation.mutate({
        sku: (values.sku as string) || null,
        barcode: (values.barcode as string) || null,
        name: String(values.name ?? ''),
        categoryId: (values.categoryId as string) || null,
        unitId: String(values.unitId),
        defaultSalePrice: Number(values.defaultSalePrice ?? 0),
        minStock: Number(values.minStock ?? 0),
        specification: (values.specification as string) || null,
        notes: (values.notes as string) || null,
        openingStock: Number(values.openingStock ?? 0),
        openingCost: Number(values.openingCost ?? 0),
      });
    }
  };

  return (
    <Modal
      title={isEditing ? `Cập nhật Hàng hóa (${editingProduct?.sku})` : 'Thêm Hàng hóa mới'}
      open={open}
      onCancel={onClose}
      onOk={() => form.submit()}
      confirmLoading={createMutation.isPending || updateMutation.isPending}
      okText={isEditing ? 'Lưu thay đổi' : 'Tạo hàng hóa'}
      cancelText="Hủy"
      width={680}
    >
      <Form form={form} layout="vertical" onFinish={handleSubmit} className="pt-2">
        <div className="grid grid-cols-1 sm:grid-cols-2 gap-x-4">
          <Form.Item
            name="sku"
            label="Mã hàng (SKU)"
            rules={isEditing ? [{ required: true, message: 'Vui lòng nhập SKU' }] : []}
            tooltip={!isEditing ? 'Bỏ trống để hệ thống tự sinh mã SP-00001' : undefined}
          >
            <Input placeholder={isEditing ? 'SP-00001' : 'Tự sinh nếu bỏ trống (SP-00001)'} />
          </Form.Item>

          <Form.Item name="barcode" label="Mã vạch (Barcode)">
            <Input placeholder="Quét hoặc nhập mã vạch..." />
          </Form.Item>

          <Form.Item
            name="name"
            label="Tên hàng hóa"
            className="sm:col-span-2"
            rules={[{ required: true, message: 'Vui lòng nhập tên hàng hóa' }]}
          >
            <Input placeholder="VD: Thép hộp mạ kẽm Hòa Phát 40x40" />
          </Form.Item>

          <Form.Item name="categoryId" label="Nhóm hàng">
            <TreeSelect
              allowClear
              placeholder="Chọn nhóm hàng..."
              treeData={mapCategoryTreeOptions(categoryTree)}
              treeDefaultExpandAll
            />
          </Form.Item>

          <Form.Item
            name="unitId"
            label="Đơn vị tính"
            rules={[{ required: true, message: 'Vui lòng chọn đơn vị tính' }]}
          >
            <Select
              placeholder="Chọn ĐVT"
              options={units.map((u) => ({ value: u.id, label: u.name }))}
            />
          </Form.Item>

          <Form.Item name="defaultSalePrice" label="Giá bán niêm yết">
            <CurrencyInput />
          </Form.Item>

          <Form.Item name="minStock" label="Định mức tồn tối thiểu">
            <InputNumber<number> min={0} precision={4} className="w-full tabular-nums" />
          </Form.Item>

          {!isEditing && (
            <>
              <Form.Item name="openingStock" label="Tồn kho đầu kỳ">
                <InputNumber<number> min={0} precision={4} className="w-full tabular-nums" />
              </Form.Item>

              {canViewCost && (
                <Form.Item name="openingCost" label="Giá vốn đầu kỳ (MAC)">
                  <CurrencyInput />
                </Form.Item>
              )}
            </>
          )}

          <Form.Item name="specification" label="Quy cách (hiện trên phiếu giao hàng)">
            <Input placeholder="VD: 6 mét / cây, thùng 24 lon" />
          </Form.Item>

          <Form.Item name="notes" label="Ghi chú" className="sm:col-span-2">
            <Input.TextArea rows={2} placeholder="Ghi chú thêm về hàng hóa..." />
          </Form.Item>

          {isEditing && (
            <Form.Item name="isActive" label="Đang kinh doanh" valuePropName="checked">
              <Switch />
            </Form.Item>
          )}
        </div>
      </Form>
    </Modal>
  );
}

export interface OpeningStockModalProps {
  product: ProductSummaryDto | null;
  onClose: () => void;
}

export function OpeningStockModal({ product, onClose }: OpeningStockModalProps) {
  const queryClient = useQueryClient();
  const [form] = Form.useForm();

  useEffect(() => {
    if (product) {
      form.setFieldsValue({
        quantity: product.currentStock,
        unitCost: product.currentAvgCost ?? 0,
        notes: 'Nhập tồn đầu kỳ',
      });
    }
  }, [product, form]);

  const mutation = useMutation({
    mutationFn: (vals: { quantity: number; unitCost: number; notes?: string }) =>
      apiEndpoints.setProductOpeningStock(product!.id, vals),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['products'] });
      void queryClient.invalidateQueries({ queryKey: ['products-quick-search'] });
      void queryClient.invalidateQueries({ queryKey: ['inventory-summary-report'] });
      void queryClient.invalidateQueries({ queryKey: ['product-stock-card'] });
      message.success('Đã cập nhật tồn kho & giá vốn đầu kỳ.');
      onClose();
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  return (
    <Modal
      title={product ? `Tồn & Giá vốn đầu kỳ — ${product.sku}` : 'Tồn đầu kỳ'}
      open={Boolean(product)}
      onCancel={onClose}
      onOk={() => form.submit()}
      confirmLoading={mutation.isPending}
      okText="Lưu tồn đầu kỳ"
      cancelText="Hủy"
    >
      <Form form={form} layout="vertical" onFinish={(vals) => mutation.mutate(vals)} className="pt-2">
        <Form.Item
          name="quantity"
          label="Số lượng tồn đầu kỳ"
          rules={[{ required: true, message: 'Nhập số lượng tồn đầu kỳ' }]}
        >
          <InputNumber<number> min={0} precision={4} className="w-full tabular-nums" />
        </Form.Item>
        <Form.Item
          name="unitCost"
          label="Giá vốn đơn vị đầu kỳ"
          rules={[{ required: true, message: 'Nhập giá vốn đầu kỳ' }]}
        >
          <CurrencyInput />
        </Form.Item>
        <Form.Item name="notes" label="Ghi chú sổ kho">
          <Input />
        </Form.Item>
      </Form>
    </Modal>
  );
}

export interface AdjustStockModalProps {
  product: ProductSummaryDto | null;
  canViewCost: boolean;
  onClose: () => void;
}

export function AdjustStockModal({ product, canViewCost, onClose }: AdjustStockModalProps) {
  const queryClient = useQueryClient();
  const [form] = Form.useForm<{
    actualQty: number;
    unitCost?: number;
    transactionDate?: Dayjs;
    notes?: string;
  }>();

  const watchedActualQty = Form.useWatch('actualQty', form);
  const watchedTxDate = Form.useWatch('transactionDate', form);

  const previewStateQuery = useQuery({
    queryKey: [
      'stocktake-preview-state',
      product?.id,
      watchedTxDate ? watchedTxDate.toISOString() : 'now',
    ],
    queryFn: () =>
      apiEndpoints.previewStocktakeState({
        stocktakeDate: (watchedTxDate ?? dayjs()).toISOString(),
        productIds: [product!.id],
      }),
    enabled: Boolean(product && watchedTxDate),
    staleTime: 10_000,
  });

  const previewItem = previewStateQuery.data?.[0];
  const currentStock = previewItem?.systemQty ?? product?.currentStock ?? 0;
  const currentAvgCost = previewItem?.avgCost ?? product?.currentAvgCost ?? 0;
  const varianceQty =
    typeof watchedActualQty === 'number' && Number.isFinite(watchedActualQty)
      ? Number((watchedActualQty - currentStock).toFixed(4))
      : 0;

  useEffect(() => {
    if (product) {
      form.setFieldsValue({
        actualQty: product.currentStock,
        unitCost: product.currentAvgCost ?? 0,
        transactionDate: dayjs(),
        notes: 'Kiểm kê điều chỉnh tồn kho',
      });
    }
  }, [product, form]);

  useEffect(() => {
    if (previewItem && !form.isFieldTouched('unitCost')) {
      form.setFieldValue('unitCost', previewItem.avgCost ?? 0);
    }
  }, [previewItem, form]);

  const mutation = useMutation({
    mutationFn: (vals: {
      actualQty: number;
      unitCost?: number;
      transactionDate?: Dayjs;
      notes?: string;
    }) =>
      apiEndpoints.adjustProductStock(product!.id, {
        actualQty: vals.actualQty,
        unitCost:
          varianceQty > 0 && form.isFieldTouched('unitCost') ? vals.unitCost : undefined,
        transactionDate: vals.transactionDate ? vals.transactionDate.toISOString() : undefined,
        notes: vals.notes,
      }),
    onSuccess: (res) => {
      void queryClient.invalidateQueries({ queryKey: ['products'] });
      void queryClient.invalidateQueries({ queryKey: ['products-quick-search'] });
      void queryClient.invalidateQueries({ queryKey: ['stocktakes'] });
      void queryClient.invalidateQueries({ queryKey: ['inventory-summary-report'] });
      void queryClient.invalidateQueries({ queryKey: ['product-stock-card'] });
      message.success(`Đã lập phiếu kiểm kê ${res.stocktakeVoucher.code} và cập nhật tồn kho.`);
      onClose();
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  return (
    <Modal
      title={product ? `Điều chỉnh tồn kho — ${product.sku}` : 'Điều chỉnh tồn kho'}
      open={Boolean(product)}
      onCancel={onClose}
      onOk={() => form.submit()}
      confirmLoading={mutation.isPending}
      okButtonProps={{ disabled: varianceQty === 0 }}
      okText="Xác nhận điều chỉnh"
      cancelText="Hủy"
      width={520}
    >
      {product && (
        <div className="space-y-3 pt-1">
          <div className="rounded-md border border-slate-200 bg-slate-50 p-3 text-xs space-y-1.5">
            <div className="font-semibold text-slate-800">{product.name}</div>
            <div className="flex flex-wrap gap-x-5 gap-y-1 text-slate-600">
              <span>
                Tồn sổ sách tại ngày chọn:{' '}
                <strong className="text-slate-900 tabular-nums">
                  {formatQty(currentStock)} {product.unitName}
                </strong>
              </span>
              {canViewCost && (
                <span>
                  Giá vốn bình quân:{' '}
                  <strong className="text-slate-900 tabular-nums">
                    {formatUnitPrice(currentAvgCost)}
                  </strong>
                </span>
              )}
            </div>
          </div>

          <Form
            form={form}
            layout="vertical"
            onFinish={(vals) => mutation.mutate(vals)}
            className="pt-1"
          >
            <div className="grid grid-cols-1 sm:grid-cols-2 gap-x-3">
              <Form.Item
                name="actualQty"
                label="Số lượng thực tế kiểm kê"
                rules={[{ required: true, message: 'Nhập số lượng thực tế' }]}
              >
                <InputNumber<number> min={0} precision={4} className="w-full tabular-nums" />
              </Form.Item>

              <Form.Item label="Chênh lệch">
                <div className="h-8 px-2.5 rounded border border-slate-200 bg-slate-50 flex items-center justify-between text-xs">
                  {varianceQty > 0 ? (
                    <>
                      <span className="font-bold text-emerald-700 tabular-nums">
                        +{formatQty(varianceQty)} {product.unitName}
                      </span>
                      <Tag color="green" className="m-0 text-[11px]">
                        Kiểm kê thừa
                      </Tag>
                    </>
                  ) : varianceQty < 0 ? (
                    <>
                      <span className="font-bold text-amber-700 tabular-nums">
                        {formatQty(varianceQty)} {product.unitName}
                      </span>
                      <Tag color="orange" className="m-0 text-[11px]">
                        Kiểm kê thiếu
                      </Tag>
                    </>
                  ) : (
                    <>
                      <span className="text-slate-500 tabular-nums">0</span>
                      <Tag className="m-0 text-[11px]">Khớp sổ</Tag>
                    </>
                  )}
                </div>
              </Form.Item>
            </div>

            {canViewCost && varianceQty > 0 && (
              <Form.Item
                name="unitCost"
                label="Đơn giá vốn nhập điều chỉnh"
                rules={[{ required: true, message: 'Nhập đơn giá vốn điều chỉnh' }]}
                extra="Mặc định lấy bằng giá vốn bình quân hiện tại để giữ nguyên MAC; chỉnh nếu cần tính lại MAC theo lô thừa."
              >
                <CurrencyInput />
              </Form.Item>
            )}

            {canViewCost && varianceQty < 0 && (
              <Alert
                type="info"
                showIcon
                className="mb-3 text-xs"
                message={`Xuất giảm kho theo giá vốn bình quân hiện tại (${formatUnitPrice(currentAvgCost)}). Không làm thay đổi MAC.`}
              />
            )}

            <Form.Item name="transactionDate" label="Thời điểm kiểm kê">
              <DatePicker showTime format="DD/MM/YYYY HH:mm" className="w-full" />
            </Form.Item>

            <Form.Item name="notes" label="Lý do / Ghi chú phiếu kiểm kê">
              <Input placeholder="VD: Kiểm kê định kỳ, hao hụt, hư hỏng..." />
            </Form.Item>
          </Form>
        </div>
      )}
    </Modal>
  );
}

export interface ProductImportModalProps {
  open: boolean;
  onClose: () => void;
}

export function ProductImportModal({ open, onClose }: ProductImportModalProps) {
  const queryClient = useQueryClient();
  const [step, setStep] = useState(0);
  const [selectedFile, setSelectedFile] = useState<File | null>(null);
  const [preview, setPreview] = useState<ProductImportPreviewResponse | null>(null);
  const [confirmResult, setConfirmResult] = useState<ProductImportConfirmResponse | null>(null);

  const resetModal = () => {
    setStep(0);
    setSelectedFile(null);
    setPreview(null);
    setConfirmResult(null);
    onClose();
  };

  const previewMutation = useMutation({
    mutationFn: (file: File) => apiEndpoints.previewProductImport(file),
    onSuccess: (res) => {
      setPreview(res);
      setStep(1);
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const confirmMutation = useMutation({
    mutationFn: (file: File) => apiEndpoints.confirmProductImport(file),
    onSuccess: (res) => {
      setConfirmResult(res);
      setStep(2);
      void queryClient.invalidateQueries({ queryKey: ['products'] });
      void queryClient.invalidateQueries({ queryKey: ['products-quick-search'] });
      void queryClient.invalidateQueries({ queryKey: ['categories'] });
      void queryClient.invalidateQueries({ queryKey: ['units'] });
      void queryClient.invalidateQueries({ queryKey: ['inventory-summary-report'] });
      void queryClient.invalidateQueries({ queryKey: ['product-stock-card'] });
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const fileList: UploadFile[] = selectedFile
    ? [{ uid: '-1', name: selectedFile.name, status: 'done' }]
    : [];

  return (
    <Modal
      title="Import Danh mục Hàng hóa từ Excel (.xlsx)"
      open={open}
      onCancel={resetModal}
      width={900}
      footer={null}
    >
      <div className="space-y-4 py-2">
        <Steps
          size="small"
          current={step}
          items={[
            { title: '1. Tải mẫu & Chọn file' },
            { title: '2. Kiểm tra dữ liệu' },
            { title: '3. Hoàn tất Import' },
          ]}
        />

        {step === 0 && (
          <div className="space-y-4">
            <div className="flex flex-wrap items-center justify-between gap-2 bg-slate-50 border border-slate-200 rounded-md p-3">
              <div className="text-xs text-slate-600">
                Sử dụng file mẫu FinDesk chuẩn cột để tự động tạo Nhóm hàng, ĐVT và Tồn đầu kỳ.
              </div>
              <Button
                icon={<DownloadOutlined />}
                onClick={() => void apiEndpoints.downloadProductImportTemplate()}
              >
                Tải file Excel mẫu
              </Button>
            </div>

            <Upload.Dragger
              accept=".xlsx"
              maxCount={1}
              fileList={fileList}
              beforeUpload={(file) => {
                setSelectedFile(file);
                return false;
              }}
              onRemove={() => setSelectedFile(null)}
            >
              <p className="ant-upload-drag-icon">
                <InboxOutlined />
              </p>
              <p className="ant-upload-text text-sm">
                Kéo thả file <code>.xlsx</code> vào đây hoặc bấm để chọn file
              </p>
              <p className="ant-upload-hint text-xs">
                Hỗ trợ nhập hàng loạt danh mục sản phẩm, nhóm hàng, ĐVT và tồn đầu kỳ từ file Excel (.xlsx).
              </p>
            </Upload.Dragger>

            <div className="flex justify-end gap-2">
              <Button onClick={resetModal}>Đóng</Button>
              <Button
                type="primary"
                disabled={!selectedFile}
                loading={previewMutation.isPending}
                onClick={() => selectedFile && previewMutation.mutate(selectedFile)}
              >
                Kiểm tra file Excel
              </Button>
            </div>
          </div>
        )}

        {step === 1 && preview && (
          <div className="space-y-3">
            <div className="flex flex-wrap items-center gap-2">
              <Tag color="blue">Tổng số dòng: {preview.totalRows}</Tag>
              <Tag color="green">Hợp lệ: {preview.validCount}</Tag>
              <Tag color={preview.errorCount > 0 ? 'red' : 'default'}>
                Lỗi: {preview.errorCount}
              </Tag>
            </div>

            {preview.errorCount > 0 && (
              <Alert
                type="error"
                showIcon
                message={`Phát hiện ${preview.errorCount} dòng không hợp lệ. Vui lòng sửa lại file Excel và tải lên lại.`}
              />
            )}

            <Table<ProductImportRowPreviewDto>
              size="small"
              rowKey="rowNumber"
              dataSource={preview.rows}
              pagination={{ pageSize: 10 }}
              scroll={{ x: true, y: 300 }}
              columns={[
                { title: 'Dòng', dataIndex: 'rowNumber', width: 65 },
                { title: 'SKU', dataIndex: 'sku', width: 110, render: (v: string | null) => v || 'Tự sinh' },
                { title: 'Tên hàng', dataIndex: 'name', width: 220 },
                { title: 'Nhóm', dataIndex: 'categoryName', width: 130 },
                { title: 'ĐVT', dataIndex: 'unitName', width: 80 },
                {
                  title: 'Giá bán',
                  dataIndex: 'defaultSalePrice',
                  align: 'right',
                  width: 110,
                  render: (v: number) => <span className="tabular-nums">{formatVnd(v)}</span>,
                },
                {
                  title: 'Tồn ĐK',
                  dataIndex: 'openingStock',
                  align: 'right',
                  width: 90,
                  render: (v: number) => <span className="tabular-nums">{formatQty(v)}</span>,
                },
                {
                  title: 'Kết quả',
                  key: 'status',
                  render: (_, r) =>
                    r.isValid ? (
                      <Tag color="green" className="m-0">Hợp lệ</Tag>
                    ) : (
                      <span className="text-xs text-red-600 font-medium">{r.errorMessage}</span>
                    ),
                },
              ]}
            />

            <div className="flex justify-between">
              <Button onClick={() => setStep(0)}>Chọn file khác</Button>
              <Space>
                <Button onClick={resetModal}>Hủy</Button>
                <Button
                  type="primary"
                  disabled={preview.errorCount > 0 || preview.validCount === 0}
                  loading={confirmMutation.isPending}
                  onClick={() => selectedFile && confirmMutation.mutate(selectedFile)}
                >
                  Xác nhận Import {preview.validCount} mặt hàng
                </Button>
              </Space>
            </div>
          </div>
        )}

        {step === 2 && confirmResult && (
          <div className="py-6 text-center space-y-3">
            <CheckCircleOutlined className="text-4xl text-emerald-600" />
            <h3 className="text-base font-semibold text-slate-900 m-0">
              Import thành công {confirmResult.importedCount} mã hàng!
            </h3>
            <p className="text-xs text-slate-600 m-0">
              Đã tạo mới {confirmResult.createdCategoriesCount} nhóm hàng và{' '}
              {confirmResult.createdUnitsCount} đơn vị tính.
            </p>
            <Button type="primary" onClick={resetModal}>
              Hoàn tất
            </Button>
          </div>
        )}
      </div>
    </Modal>
  );
}

export interface TaxonomyManagerModalProps {
  open: boolean;
  categories: CategoryDto[];
  units: UnitDto[];
  onClose: () => void;
}

export function TaxonomyManagerModal({
  open,
  categories,
  units,
  onClose,
}: TaxonomyManagerModalProps) {
  const queryClient = useQueryClient();
  const [catName, setCatName] = useState('');
  const [catParentId, setCatParentId] = useState<string | undefined>(undefined);
  const [unitName, setUnitName] = useState('');
  const [showInactive, setShowInactive] = useState(false);

  const allCategoriesQuery = useQuery({
    queryKey: ['categories', 'all-including-inactive'],
    queryFn: () => apiEndpoints.getCategories(true),
    enabled: open && showInactive,
  });

  const allUnitsQuery = useQuery({
    queryKey: ['units', 'all-including-inactive'],
    queryFn: () => apiEndpoints.getUnits(true),
    enabled: open && showInactive,
  });

  const displayedCategories = useMemo(() => {
    if (!showInactive) {
      return categories;
    }
    const source = allCategoriesQuery.data ?? categories;
    return [...source].sort((a, b) => Number(b.isActive) - Number(a.isActive));
  }, [showInactive, allCategoriesQuery.data, categories]);

  const displayedUnits = useMemo(() => {
    if (!showInactive) {
      return units;
    }
    const source = allUnitsQuery.data ?? units;
    return [...source].sort((a, b) => Number(b.isActive) - Number(a.isActive));
  }, [showInactive, allUnitsQuery.data, units]);

  const categoryById = useMemo(
    () => new Map(displayedCategories.map((c) => [c.id, c])),
    [displayedCategories],
  );

  const createCatMutation = useMutation({
    mutationFn: () =>
      apiEndpoints.createCategory({ name: catName, parentId: catParentId || null }),
    onSuccess: () => {
      setCatName('');
      void queryClient.invalidateQueries({ queryKey: ['categories'] });
      message.success('Đã thêm nhóm hàng.');
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const deleteCatMutation = useMutation({
    mutationFn: (id: string) => apiEndpoints.deleteCategory(id),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['categories'] });
      message.success('Đã xóa nhóm hàng.');
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const restoreCatMutation = useMutation({
    mutationFn: (cat: CategoryDto) =>
      apiEndpoints.updateCategory(cat.id, {
        name: cat.name,
        parentId: cat.parentId,
        description: cat.description,
        sortOrder: cat.sortOrder,
        isActive: true,
      }),
    onSuccess: (restored) => {
      void queryClient.invalidateQueries({ queryKey: ['categories'] });
      message.success(`Đã khôi phục nhóm hàng "${restored.name}".`);
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const createUnitMutation = useMutation({
    mutationFn: () => apiEndpoints.createUnit({ name: unitName }),
    onSuccess: () => {
      setUnitName('');
      void queryClient.invalidateQueries({ queryKey: ['units'] });
      message.success('Đã thêm đơn vị tính.');
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const deleteUnitMutation = useMutation({
    mutationFn: (id: string) => apiEndpoints.deleteUnit(id),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: ['units'] });
      message.success('Đã xóa đơn vị tính.');
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const restoreUnitMutation = useMutation({
    mutationFn: (unit: UnitDto) =>
      apiEndpoints.updateUnit(unit.id, {
        name: unit.name,
        description: unit.description,
        isActive: true,
      }),
    onSuccess: (restored) => {
      void queryClient.invalidateQueries({ queryKey: ['units'] });
      message.success(`Đã khôi phục đơn vị tính "${restored.name}".`);
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  return (
    <Modal
      title="Quản lý Nhóm hàng (tối đa 3 cấp) & Đơn vị tính"
      open={open}
      onCancel={onClose}
      footer={<Button onClick={onClose}>Đóng</Button>}
      width={740}
    >
      <Tabs
        tabBarExtraContent={
          <Space size={6}>
            <span className="text-xs text-slate-600">Hiện mục đã ẩn</span>
            <Switch size="small" checked={showInactive} onChange={setShowInactive} />
          </Space>
        }
        items={[
          {
            key: 'categories',
            label: `Nhóm hàng (${displayedCategories.length})`,
            children: (
              <div className="space-y-3">
                <div className="flex flex-wrap gap-2">
                  <Input
                    className="flex-1 min-w-[180px]"
                    placeholder="Tên nhóm hàng mới..."
                    value={catName}
                    onChange={(e) => setCatName(e.target.value)}
                  />
                  <Select
                    allowClear
                    className="w-52"
                    placeholder="Nhóm cha (nếu có)"
                    value={catParentId}
                    onChange={setCatParentId}
                    options={categories.map((c) => ({
                      value: c.id,
                      label: c.parentName ? `${c.parentName} › ${c.name}` : c.name,
                    }))}
                  />
                  <Button
                    type="primary"
                    icon={<PlusOutlined />}
                    disabled={!catName.trim()}
                    loading={createCatMutation.isPending}
                    onClick={() => createCatMutation.mutate()}
                  >
                    Thêm
                  </Button>
                </div>

                <Table<CategoryDto>
                  size="small"
                  rowKey="id"
                  pagination={false}
                  scroll={{ y: 240 }}
                  loading={showInactive && allCategoriesQuery.isFetching}
                  dataSource={displayedCategories}
                  columns={[
                    {
                      title: 'Tên nhóm',
                      dataIndex: 'name',
                      render: (name: string, r) => (
                        <span className={r.isActive ? undefined : 'text-slate-400'}>{name}</span>
                      ),
                    },
                    { title: 'Nhóm cha', dataIndex: 'parentName', render: (v: string | null) => v || '—' },
                    { title: 'Số SP', dataIndex: 'productCount', width: 70, align: 'right' },
                    ...(showInactive
                      ? [
                          {
                            title: 'Trạng thái',
                            dataIndex: 'isActive',
                            width: 95,
                            render: (active: boolean) =>
                              active ? (
                                <Tag color="green" className="m-0">
                                  Đang dùng
                                </Tag>
                              ) : (
                                <Tag color="default" className="m-0">
                                  Đã ẩn
                                </Tag>
                              ),
                          },
                        ]
                      : []),
                    {
                      title: '',
                      width: 110,
                      align: 'right',
                      render: (_, r) => {
                        if (r.isActive) {
                          return (
                            <Popconfirm
                              title="Xóa nhóm hàng này?"
                              description="Nếu đã có sản phẩm, nhóm sẽ chuyển sang trạng thái Đã ẩn."
                              onConfirm={() => deleteCatMutation.mutate(r.id)}
                            >
                              <Button size="small" type="text" danger icon={<DeleteOutlined />} />
                            </Popconfirm>
                          );
                        }

                        const parent = r.parentId ? categoryById.get(r.parentId) : undefined;
                        if (parent && !parent.isActive) {
                          return (
                            <Tooltip title={`Cần khôi phục nhóm cha "${parent.name}" trước`}>
                              <Button
                                size="small"
                                type="link"
                                icon={<RollbackOutlined />}
                                disabled
                              >
                                Khôi phục
                              </Button>
                            </Tooltip>
                          );
                        }

                        return (
                          <Popconfirm
                            title={`Khôi phục nhóm hàng "${r.name}"?`}
                            onConfirm={() => restoreCatMutation.mutate(r)}
                          >
                            <Button
                              size="small"
                              type="link"
                              icon={<RollbackOutlined />}
                              loading={
                                restoreCatMutation.isPending &&
                                restoreCatMutation.variables?.id === r.id
                              }
                            >
                              Khôi phục
                            </Button>
                          </Popconfirm>
                        );
                      },
                    },
                  ]}
                />
              </div>
            ),
          },
          {
            key: 'units',
            label: `Đơn vị tính (${displayedUnits.length})`,
            children: (
              <div className="space-y-3">
                <div className="flex gap-2">
                  <Input
                    placeholder="Tên ĐVT mới (VD: Cuộn, Bao, Tấm)..."
                    value={unitName}
                    onChange={(e) => setUnitName(e.target.value)}
                  />
                  <Button
                    type="primary"
                    icon={<PlusOutlined />}
                    disabled={!unitName.trim()}
                    loading={createUnitMutation.isPending}
                    onClick={() => createUnitMutation.mutate()}
                  >
                    Thêm
                  </Button>
                </div>

                <Table<UnitDto>
                  size="small"
                  rowKey="id"
                  pagination={false}
                  scroll={{ y: 240 }}
                  loading={showInactive && allUnitsQuery.isFetching}
                  dataSource={displayedUnits}
                  columns={[
                    {
                      title: 'Đơn vị tính',
                      dataIndex: 'name',
                      render: (name: string, r) => (
                        <span className={r.isActive ? undefined : 'text-slate-400'}>{name}</span>
                      ),
                    },
                    { title: 'Số SP', dataIndex: 'productCount', width: 70, align: 'right' },
                    ...(showInactive
                      ? [
                          {
                            title: 'Trạng thái',
                            dataIndex: 'isActive',
                            width: 95,
                            render: (active: boolean) =>
                              active ? (
                                <Tag color="green" className="m-0">
                                  Đang dùng
                                </Tag>
                              ) : (
                                <Tag color="default" className="m-0">
                                  Đã ẩn
                                </Tag>
                              ),
                          },
                        ]
                      : []),
                    {
                      title: '',
                      width: 110,
                      align: 'right',
                      render: (_, r) =>
                        r.isActive ? (
                          <Popconfirm
                            title="Xóa đơn vị tính này?"
                            description="Nếu đã gắn với sản phẩm, ĐVT sẽ chuyển sang trạng thái Đã ẩn."
                            onConfirm={() => deleteUnitMutation.mutate(r.id)}
                          >
                            <Button size="small" type="text" danger icon={<DeleteOutlined />} />
                          </Popconfirm>
                        ) : (
                          <Popconfirm
                            title={`Khôi phục đơn vị tính "${r.name}"?`}
                            onConfirm={() => restoreUnitMutation.mutate(r)}
                          >
                            <Button
                              size="small"
                              type="link"
                              icon={<RollbackOutlined />}
                              loading={
                                restoreUnitMutation.isPending &&
                                restoreUnitMutation.variables?.id === r.id
                              }
                            >
                              Khôi phục
                            </Button>
                          </Popconfirm>
                        ),
                    },
                  ]}
                />
              </div>
            ),
          },
        ]}
      />
    </Modal>
  );
}
