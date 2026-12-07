import { useEffect, useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Button,
  Descriptions,
  Input,
  Popconfirm,
  Radio,
  Space,
  Tag,
  Tree,
  message,
} from 'antd';
import type { DataNode } from 'antd/es/tree';
import type { ColumnsType } from 'antd/es/table';
import {
  AppstoreAddOutlined,
  AuditOutlined,
  DeleteOutlined,
  EditOutlined,
  InboxOutlined,
  UploadOutlined,
} from '@ant-design/icons';
import { apiEndpoints } from '../../api/endpoints';
import { getApiErrorMessage } from '../../api/httpClient';
import {
  CompactDataTable,
  renderMoneyCell,
  renderQtyCell,
} from '../../components/layout/CompactDataTable';
import { ManagementPageShell } from '../../components/layout/ManagementPageShell';
import { TableToolbar, type ColumnOption } from '../../components/layout/TableToolbar';
import { useAuthStore } from '../../stores/useAuthStore';
import type { CategoryTreeNodeDto, ProductSummaryDto } from '../../types/api';
import { formatQty, formatVnd } from '../../utils/formatters';
import {
  AdjustStockModal,
  OpeningStockModal,
  ProductFormModal,
  ProductImportModal,
  TaxonomyManagerModal,
} from './ProductModals';

type StockFilter = 'all' | 'in_stock' | 'low_stock' | 'out_of_stock';
type StatusFilter = 'all' | 'active' | 'inactive';

function toTreeDataNodes(nodes: CategoryTreeNodeDto[]): DataNode[] {
  return nodes.map((n) => ({
    key: n.id,
    title: `${n.name} (${n.productCount})`,
    children: n.children.length > 0 ? toTreeDataNodes(n.children) : undefined,
  }));
}

export function ProductsPage() {
  const queryClient = useQueryClient();
  const user = useAuthStore((s) => s.user);
  const canViewCost = Boolean(user?.canViewCostAndProfit);
  const canManageCatalog = user?.role === 'Admin' || user?.role === 'Accountant';

  const [search, setSearch] = useState('');
  const [selectedCategoryId, setSelectedCategoryId] = useState<string | null>(null);
  const [stockFilter, setStockFilter] = useState<StockFilter>('all');
  const [statusFilter, setStatusFilter] = useState<StatusFilter>('active');
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(50);

  const [formModalOpen, setFormModalOpen] = useState(false);
  const [editingProduct, setEditingProduct] = useState<ProductSummaryDto | null>(null);
  const [openingStockProduct, setOpeningStockProduct] = useState<ProductSummaryDto | null>(null);
  const [adjustStockProduct, setAdjustStockProduct] = useState<ProductSummaryDto | null>(null);
  const [importModalOpen, setImportModalOpen] = useState(false);
  const [taxonomyOpen, setTaxonomyOpen] = useState(false);

  const columnOptions: ColumnOption[] = useMemo(
    () => [
      { key: 'sku', label: 'Mã hàng (SKU)', locked: true },
      { key: 'name', label: 'Tên hàng hóa', locked: true },
      { key: 'categoryName', label: 'Nhóm hàng' },
      { key: 'unitName', label: 'ĐVT' },
      { key: 'defaultSalePrice', label: 'Giá bán' },
      ...(canViewCost ? [{ key: 'currentAvgCost', label: 'Giá vốn TB' }] : []),
      { key: 'currentStock', label: 'Tồn kho' },
      { key: 'isActive', label: 'Trạng thái' },
    ],
    [canViewCost],
  );

  const [visibleColumns, setVisibleColumns] = useState<string[]>(() => [
    'sku',
    'name',
    'categoryName',
    'unitName',
    'defaultSalePrice',
    ...(canViewCost ? ['currentAvgCost'] : []),
    'currentStock',
    'isActive',
  ]);

  useEffect(() => {
    setPage(1);
  }, [search, selectedCategoryId, stockFilter, statusFilter]);

  const queryParams = useMemo(
    () => ({
      search: search.trim() || undefined,
      categoryId: selectedCategoryId || undefined,
      stockStatus: stockFilter === 'all' ? undefined : stockFilter,
      isActive: statusFilter === 'all' ? undefined : statusFilter === 'active',
      page,
      pageSize,
    }),
    [search, selectedCategoryId, stockFilter, statusFilter, page, pageSize],
  );

  const productsQuery = useQuery({
    queryKey: ['products', 'paged', queryParams],
    queryFn: () => apiEndpoints.getProductsPaged(queryParams),
  });

  const categoriesQuery = useQuery({
    queryKey: ['categories', 'flat'],
    queryFn: () => apiEndpoints.getCategories(false),
  });

  const categoryTreeQuery = useQuery({
    queryKey: ['categories', 'tree'],
    queryFn: () => apiEndpoints.getCategoryTree(false),
  });

  const unitsQuery = useQuery({
    queryKey: ['units'],
    queryFn: () => apiEndpoints.getUnits(false),
  });

  const deleteMutation = useMutation({
    mutationFn: (id: string) => apiEndpoints.deleteProduct(id),
    onSuccess: (res) => {
      void queryClient.invalidateQueries({ queryKey: ['products'] });
      void queryClient.invalidateQueries({ queryKey: ['products-quick-search'] });
      void queryClient.invalidateQueries({ queryKey: ['categories'] });
      void queryClient.invalidateQueries({ queryKey: ['inventory-summary-report'] });
      void queryClient.invalidateQueries({ queryKey: ['product-stock-card'] });
      message.success(res.message);
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const treeData: DataNode[] = useMemo(
    () => [
      { key: 'ALL', title: 'Tất cả nhóm hàng' },
      ...toTreeDataNodes(categoryTreeQuery.data ?? []),
    ],
    [categoryTreeQuery.data],
  );

  const columns: ColumnsType<ProductSummaryDto> = useMemo(
    () => [
      {
        title: 'Mã hàng',
        dataIndex: 'sku',
        key: 'sku',
        width: 120,
        render: (sku: string) => <span className="font-semibold text-[#0070F4]">{sku}</span>,
      },
      {
        title: 'Tên hàng hóa',
        dataIndex: 'name',
        key: 'name',
        render: (name: string, record) => (
          <div>
            <div className="font-medium text-slate-900">{name}</div>
            {record.specification && (
              <div className="text-[11px] text-slate-500">{record.specification}</div>
            )}
          </div>
        ),
      },
      {
        title: 'Nhóm hàng',
        dataIndex: 'categoryName',
        key: 'categoryName',
        width: 140,
        render: (val: string | null) => val || <span className="text-slate-400">—</span>,
      },
      {
        title: 'ĐVT',
        dataIndex: 'unitName',
        key: 'unitName',
        width: 80,
      },
      {
        title: <div className="text-right">Giá bán</div>,
        dataIndex: 'defaultSalePrice',
        key: 'defaultSalePrice',
        width: 130,
        align: 'right',
        render: (val: number) => renderMoneyCell(val, { strong: true }),
      },
      ...(canViewCost
        ? [
            {
              title: <div className="text-right">Giá vốn TB</div>,
              dataIndex: 'currentAvgCost',
              key: 'currentAvgCost',
              width: 130,
              align: 'right' as const,
              render: (val?: number) => renderMoneyCell(val, { muted: true }),
            },
          ]
        : []),
      {
        title: <div className="text-right">Tồn kho</div>,
        dataIndex: 'currentStock',
        key: 'currentStock',
        width: 100,
        align: 'right',
        render: (val: number, record) => (
          <span
            className={`tabular-nums font-semibold ${
              val <= 0
                ? 'text-red-600'
                : val <= record.minStock
                  ? 'text-amber-600'
                  : 'text-slate-900'
            }`}
          >
            {formatQty(val)}
          </span>
        ),
      },
      {
        title: 'Trạng thái',
        dataIndex: 'isActive',
        key: 'isActive',
        width: 120,
        render: (active: boolean) =>
          active ? (
            <Tag color="green" className="m-0">
              Đang kinh doanh
            </Tag>
          ) : (
            <Tag color="default" className="m-0">
              Ngừng bán
            </Tag>
          ),
      },
    ],
    [canViewCost],
  );

  const resetFilters = () => {
    setSearch('');
    setSelectedCategoryId(null);
    setStockFilter('all');
    setStatusFilter('active');
  };

  return (
    <ManagementPageShell
      title="Danh mục Hàng hóa"
      subtitle={
        canViewCost
          ? 'Hiển thị đầy đủ giá bán và giá vốn bình quân gia quyền di động (MAC).'
          : 'Chế độ nhân viên bán hàng: chỉ hiển thị giá bán và số lượng tồn kho.'
      }
      filterTitle="Lọc hàng hóa"
      onResetFilters={resetFilters}
      filters={
        <>
          <div>
            <div className="text-xs font-semibold text-slate-700 mb-1.5">Tìm theo mã / tên</div>
            <Input
              allowClear
              size="small"
              placeholder="SKU, tên không dấu, barcode..."
              value={search}
              onChange={(e) => setSearch(e.target.value)}
            />
          </div>

          <div>
            <div className="flex items-center justify-between mb-1">
              <span className="text-xs font-semibold text-slate-700">Nhóm hàng</span>
              {canManageCatalog && (
                <Button
                  type="link"
                  size="small"
                  className="px-0 text-[11px] h-auto"
                  icon={<AppstoreAddOutlined />}
                  onClick={() => setTaxonomyOpen(true)}
                >
                  Nhóm / ĐVT
                </Button>
              )}
            </div>
            <Tree
              blockNode
              defaultExpandAll
              selectedKeys={[selectedCategoryId ?? 'ALL']}
              treeData={treeData}
              onSelect={(keys) => {
                const first = String(keys[0] ?? 'ALL');
                setSelectedCategoryId(first === 'ALL' ? null : first);
              }}
              className="text-xs"
            />
          </div>

          <div>
            <div className="text-xs font-semibold text-slate-700 mb-1.5">Tồn kho</div>
            <Radio.Group
              value={stockFilter}
              onChange={(e) => setStockFilter(e.target.value)}
              className="flex flex-col gap-1.5"
            >
              <Radio value="all" className="text-xs">Tất cả</Radio>
              <Radio value="in_stock" className="text-xs">Còn hàng trong kho</Radio>
              <Radio value="low_stock" className="text-xs">Dưới định mức tối thiểu</Radio>
              <Radio value="out_of_stock" className="text-xs">Hết hàng</Radio>
            </Radio.Group>
          </div>

          <div>
            <div className="text-xs font-semibold text-slate-700 mb-1.5">Trạng thái</div>
            <Radio.Group
              value={statusFilter}
              onChange={(e) => setStatusFilter(e.target.value)}
              className="flex flex-col gap-1.5"
            >
              <Radio value="active" className="text-xs">Đang kinh doanh</Radio>
              <Radio value="inactive" className="text-xs">Ngừng bán</Radio>
              <Radio value="all" className="text-xs">Tất cả</Radio>
            </Radio.Group>
          </div>
        </>
      }
      toolbar={
        <TableToolbar
          searchPlaceholder="Tìm nhanh theo mã SKU, barcode hoặc tên hàng không dấu..."
          searchValue={search}
          onSearchChange={setSearch}
          addLabel="Thêm hàng hóa"
          onAdd={
            canManageCatalog
              ? () => {
                  setEditingProduct(null);
                  setFormModalOpen(true);
                }
              : undefined
          }
          onExportExcel={() => void apiEndpoints.exportProductsExcel(queryParams)}
          columnOptions={columnOptions}
          visibleColumnKeys={visibleColumns}
          onVisibleColumnsChange={setVisibleColumns}
          extraActions={
            canManageCatalog ? (
              <Button icon={<UploadOutlined />} onClick={() => setImportModalOpen(true)}>
                Import Excel
              </Button>
            ) : undefined
          }
        />
      }
    >
      <CompactDataTable<ProductSummaryDto>
        rowKey="id"
        loading={productsQuery.isLoading}
        columns={columns}
        visibleColumnKeys={visibleColumns}
        dataSource={productsQuery.data?.items ?? []}
        pagination={{
          current: page,
          pageSize,
          total: productsQuery.data?.totalCount ?? 0,
          showSizeChanger: true,
          pageSizeOptions: ['20', '50', '100', '200'],
          onChange: (nextPage, nextSize) => {
            setPage(nextSize !== pageSize ? 1 : nextPage);
            setPageSize(nextSize);
          },
        }}
        locale={{
          emptyText: 'Không tìm thấy hàng hóa phù hợp bộ lọc.',
        }}
        expandable={{
          expandedRowRender: (record) => (
            <div className="space-y-3">
              <Descriptions size="small" column={{ xs: 1, sm: 2, md: 3 }}>
                <Descriptions.Item label="Mã vạch (Barcode)">
                  {record.barcode || '—'}
                </Descriptions.Item>
                <Descriptions.Item label="Nhóm hàng">
                  {record.categoryName || 'Chưa phân nhóm'}
                </Descriptions.Item>
                <Descriptions.Item label="Định mức tồn tối thiểu">
                  {renderQtyCell(record.minStock)}
                </Descriptions.Item>
                <Descriptions.Item label="Giá bán niêm yết">
                  <span className="font-semibold tabular-nums">
                    {formatVnd(record.defaultSalePrice)}
                  </span>
                </Descriptions.Item>
                {canViewCost && (
                  <Descriptions.Item label="Giá vốn bình quân">
                    <span className="font-semibold tabular-nums text-slate-700">
                      {formatVnd(record.currentAvgCost)}
                    </span>
                  </Descriptions.Item>
                )}
              </Descriptions>

              {canManageCatalog && (
                <Space wrap size={8}>
                  <Button
                    size="small"
                    icon={<EditOutlined />}
                    onClick={() => {
                      setEditingProduct(record);
                      setFormModalOpen(true);
                    }}
                  >
                    Cập nhật
                  </Button>
                  <Button
                    size="small"
                    icon={<InboxOutlined />}
                    onClick={() => setOpeningStockProduct(record)}
                  >
                    Nhập tồn đầu kỳ
                  </Button>
                  <Button
                    size="small"
                    type="primary"
                    ghost
                    icon={<AuditOutlined />}
                    onClick={() => setAdjustStockProduct(record)}
                  >
                    Điều chỉnh tồn kho
                  </Button>
                  <Popconfirm
                    title="Xóa / Ngừng kinh doanh sản phẩm này?"
                    description="Nếu đã có giao dịch, sản phẩm sẽ chuyển sang Ngừng bán."
                    onConfirm={() => deleteMutation.mutate(record.id)}
                  >
                    <Button size="small" danger icon={<DeleteOutlined />}>
                      Xóa / Ngừng bán
                    </Button>
                  </Popconfirm>
                </Space>
              )}
            </div>
          ),
        }}
      />

      <ProductFormModal
        open={formModalOpen}
        editingProduct={editingProduct}
        categoryTree={categoryTreeQuery.data ?? []}
        units={unitsQuery.data ?? []}
        canViewCost={canViewCost}
        onClose={() => {
          setFormModalOpen(false);
          setEditingProduct(null);
        }}
      />

      <OpeningStockModal
        product={openingStockProduct}
        onClose={() => setOpeningStockProduct(null)}
      />

      <AdjustStockModal
        product={adjustStockProduct}
        canViewCost={canViewCost}
        onClose={() => setAdjustStockProduct(null)}
      />

      <ProductImportModal
        open={importModalOpen}
        onClose={() => setImportModalOpen(false)}
      />

      <TaxonomyManagerModal
        open={taxonomyOpen}
        categories={categoriesQuery.data ?? []}
        units={unitsQuery.data ?? []}
        onClose={() => setTaxonomyOpen(false)}
      />
    </ManagementPageShell>
  );
}
