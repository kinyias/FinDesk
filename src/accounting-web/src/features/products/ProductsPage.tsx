import { useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { Descriptions, Input, Radio, Tag, message } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import { apiEndpoints } from '../../api/endpoints';
import {
  CompactDataTable,
  renderMoneyCell,
  renderQtyCell,
} from '../../components/layout/CompactDataTable';
import { ManagementPageShell } from '../../components/layout/ManagementPageShell';
import { TableToolbar, type ColumnOption } from '../../components/layout/TableToolbar';
import { useAuthStore } from '../../stores/useAuthStore';
import type { ProductSummaryDto } from '../../types/api';
import { formatQty, formatVnd } from '../../utils/formatters';

type StockFilter = 'all' | 'in_stock' | 'low_stock' | 'out_of_stock';
type StatusFilter = 'all' | 'active' | 'inactive';

export function ProductsPage() {
  const user = useAuthStore((s) => s.user);
  const canViewCost = Boolean(user?.canViewCostAndProfit);

  const [search, setSearch] = useState('');
  const [stockFilter, setStockFilter] = useState<StockFilter>('all');
  const [statusFilter, setStatusFilter] = useState<StatusFilter>('active');

  const columnOptions: ColumnOption[] = useMemo(
    () => [
      { key: 'sku', label: 'Mã hàng (SKU)', locked: true },
      { key: 'name', label: 'Tên hàng hóa', locked: true },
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
    'unitName',
    'defaultSalePrice',
    ...(canViewCost ? ['currentAvgCost'] : []),
    'currentStock',
    'isActive',
  ]);

  const productsQuery = useQuery({
    queryKey: ['products'],
    queryFn: apiEndpoints.getProducts,
  });

  const filteredProducts = useMemo(() => {
    const items = productsQuery.data ?? [];
    const q = search.trim().toLowerCase();

    return items.filter((item) => {
      if (q) {
        const match =
          item.sku.toLowerCase().includes(q) ||
          item.name.toLowerCase().includes(q) ||
          (item.barcode && item.barcode.toLowerCase().includes(q));
        if (!match) {
          return false;
        }
      }

      if (statusFilter === 'active' && !item.isActive) return false;
      if (statusFilter === 'inactive' && item.isActive) return false;

      if (stockFilter === 'in_stock' && item.currentStock <= 0) return false;
      if (stockFilter === 'out_of_stock' && item.currentStock > 0) return false;
      if (stockFilter === 'low_stock' && item.currentStock > item.minStock) return false;

      return true;
    });
  }, [productsQuery.data, search, stockFilter, statusFilter]);

  const columns: ColumnsType<ProductSummaryDto> = useMemo(
    () => [
      {
        title: 'Mã hàng',
        dataIndex: 'sku',
        key: 'sku',
        width: 130,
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
        title: 'ĐVT',
        dataIndex: 'unitName',
        key: 'unitName',
        width: 90,
      },
      {
        title: <div className="text-right">Giá bán</div>,
        dataIndex: 'defaultSalePrice',
        key: 'defaultSalePrice',
        width: 140,
        align: 'right',
        render: (val: number) => renderMoneyCell(val, { strong: true }),
      },
      ...(canViewCost
        ? [
            {
              title: <div className="text-right">Giá vốn TB</div>,
              dataIndex: 'currentAvgCost',
              key: 'currentAvgCost',
              width: 140,
              align: 'right' as const,
              render: (val?: number) => renderMoneyCell(val, { muted: true }),
            },
          ]
        : []),
      {
        title: <div className="text-right">Tồn kho</div>,
        dataIndex: 'currentStock',
        key: 'currentStock',
        width: 110,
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
        width: 115,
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
    setStockFilter('all');
    setStatusFilter('active');
  };

  return (
    <ManagementPageShell
      title="Danh mục Hàng hóa"
      subtitle={
        canViewCost
          ? 'Hiển thị đầy đủ giá bán và giá vốn bình quân gia quyền di động.'
          : 'Chế độ nhân viên bán hàng: ẩn hoàn toàn cột giá vốn từ Backend API.'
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
              placeholder="SKU, tên, mã vạch..."
              value={search}
              onChange={(e) => setSearch(e.target.value)}
            />
          </div>

          <div>
            <div className="text-xs font-semibold text-slate-700 mb-1.5">Tồn kho</div>
            <Radio.Group
              value={stockFilter}
              onChange={(e) => setStockFilter(e.target.value)}
              className="flex flex-col gap-1.5"
            >
              <Radio value="all" className="text-xs">
                Tất cả
              </Radio>
              <Radio value="in_stock" className="text-xs">
                Còn hàng trong kho
              </Radio>
              <Radio value="low_stock" className="text-xs">
                Dưới định mức tối thiểu
              </Radio>
              <Radio value="out_of_stock" className="text-xs">
                Hết hàng
              </Radio>
            </Radio.Group>
          </div>

          <div>
            <div className="text-xs font-semibold text-slate-700 mb-1.5">Trạng thái</div>
            <Radio.Group
              value={statusFilter}
              onChange={(e) => setStatusFilter(e.target.value)}
              className="flex flex-col gap-1.5"
            >
              <Radio value="active" className="text-xs">
                Đang kinh doanh
              </Radio>
              <Radio value="inactive" className="text-xs">
                Ngừng bán
              </Radio>
              <Radio value="all" className="text-xs">
                Tất cả
              </Radio>
            </Radio.Group>
          </div>
        </>
      }
      toolbar={
        <TableToolbar
          searchPlaceholder="Tìm theo mã SKU, barcode hoặc tên hàng..."
          searchValue={search}
          onSearchChange={setSearch}
          addLabel="Thêm hàng hóa"
          onAdd={() =>
            message.info('Form thêm/sửa và Import Excel 1.000 mã hàng sẽ hoàn thiện ở Sprint 3.')
          }
          onExportExcel={() =>
            message.info('Xuất danh mục Excel sẽ hoàn thiện ở Sprint 3.')
          }
          columnOptions={columnOptions}
          visibleColumnKeys={visibleColumns}
          onVisibleColumnsChange={setVisibleColumns}
        />
      }
    >
      <CompactDataTable<ProductSummaryDto>
        rowKey="id"
        loading={productsQuery.isLoading}
        columns={columns}
        visibleColumnKeys={visibleColumns}
        dataSource={filteredProducts}
        locale={{
          emptyText: 'Chưa có mặt hàng nào. Danh mục CRUD & Import Excel sẽ triển khai ở Sprint 3.',
        }}
        expandable={{
          expandedRowRender: (record) => (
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
          ),
        }}
      />
    </ManagementPageShell>
  );
}
