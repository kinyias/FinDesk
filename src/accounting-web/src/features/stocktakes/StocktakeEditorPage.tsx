import { useEffect, useMemo, useRef, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  Alert,
  AutoComplete,
  Button,
  Card,
  DatePicker,
  Divider,
  Input,
  InputNumber,
  Spin,
  Table,
  Tag,
  Tooltip,
  message,
} from 'antd';
import type { InputRef } from 'antd';
import type { ColumnsType } from 'antd/es/table';
import {
  ArrowLeftOutlined,
  CheckOutlined,
  DeleteOutlined,
  InfoCircleOutlined,
  SaveOutlined,
  SearchOutlined,
} from '@ant-design/icons';
import dayjs, { type Dayjs } from 'dayjs';
import { apiEndpoints } from '../../api/endpoints';
import { getApiErrorMessage } from '../../api/httpClient';
import { CurrencyInput } from '../../components/CurrencyInput';
import { useAuthStore } from '../../stores/useAuthStore';
import type {
  ProductQuickSearchDto,
  SaveStocktakeRequest,
} from '../../types/api';
import { formatQty, formatUnitPrice, formatVnd, roundMoney } from '../../utils/formatters';

interface StocktakeEditorLine {
  rowKey: string;
  productId: string;
  sku: string;
  name: string;
  unitName: string;
  systemQty: number;
  actualQty: number;
  defaultAvgCost: number;
  unitCost: number;
  unitCostTouched?: boolean;
  notes: string;
}

export function StocktakeEditorPage() {
  const navigate = useNavigate();
  const { id } = useParams<{ id: string }>();
  const isEditing = Boolean(id);
  const queryClient = useQueryClient();
  const user = useAuthStore((s) => s.user);
  const canViewCost = Boolean(user?.canViewCostAndProfit);

  const searchInputRef = useRef<InputRef>(null);

  const [lines, setLines] = useState<StocktakeEditorLine[]>([]);
  const [stocktakeDate, setStocktakeDate] = useState<Dayjs>(dayjs());
  const [notes, setNotes] = useState<string>('');
  const [initializedFromDraft, setInitializedFromDraft] = useState(false);

  const [searchText, setSearchText] = useState('');
  const [searchResults, setSearchResults] = useState<ProductQuickSearchDto[]>([]);
  const [searchingProducts, setSearchingProducts] = useState(false);

  const draftQuery = useQuery({
    queryKey: ['stocktake-detail', id],
    queryFn: () => apiEndpoints.getStocktakeById(id!),
    enabled: isEditing,
  });

  useEffect(() => {
    if (!isEditing || !draftQuery.data || initializedFromDraft) {
      return;
    }

    const d = draftQuery.data;
    if (d.status !== 'Draft') {
      message.warning(`Phiếu ${d.code} không ở trạng thái Phiếu tạm.`);
      navigate('/stocktakes', { replace: true });
      return;
    }

    setStocktakeDate(dayjs(d.stocktakeDate));
    setNotes(d.notes ?? '');
    setLines(
      d.items.map((item) => ({
        rowKey: item.id,
        productId: item.productId,
        sku: item.productSku,
        name: item.productName,
        unitName: item.unitName,
        systemQty: item.systemQty,
        actualQty: item.actualQty,
        defaultAvgCost: item.unitCost ?? 0,
        unitCost: item.unitCost ?? 0,
        unitCostTouched: item.varianceQty > 0 && (item.unitCost ?? 0) > 0,
        notes: item.notes ?? '',
      })),
    );
    setInitializedFromDraft(true);
  }, [isEditing, draftQuery.data, initializedFromDraft, navigate]);

  const lineProductIdsKey = useMemo(
    () => lines.map((l) => l.productId).sort().join(','),
    [lines],
  );

  useEffect(() => {
    const productIds = lineProductIdsKey ? lineProductIdsKey.split(',') : [];
    if (productIds.length === 0) {
      return;
    }

    let cancelled = false;
    void apiEndpoints
      .previewStocktakeState({
        stocktakeDate: stocktakeDate.toISOString(),
        productIds,
      })
      .then((states) => {
        if (cancelled || states.length === 0) {
          return;
        }
        const stateById = new Map(states.map((s) => [s.productId, s]));
        setLines((prev) =>
          prev.map((line) => {
            const st = stateById.get(line.productId);
            if (!st) {
              return line;
            }
            const nextAvg = st.avgCost ?? line.defaultAvgCost;
            return {
              ...line,
              systemQty: st.systemQty,
              defaultAvgCost: nextAvg,
              unitCost: line.unitCostTouched ? line.unitCost : nextAvg,
            };
          }),
        );
      })
      .catch(() => {
        // Keep current line values if preview lookup fails transiently
      });

    return () => {
      cancelled = true;
    };
  }, [stocktakeDate, lineProductIdsKey]);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'F3') {
        e.preventDefault();
        searchInputRef.current?.focus();
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, []);

  useEffect(() => {
    const q = searchText.trim();
    if (!q) {
      setSearchResults([]);
      return;
    }

    let cancelled = false;
    const timer = window.setTimeout(async () => {
      setSearchingProducts(true);
      try {
        const res = await apiEndpoints.quickSearchProducts(q, 15);
        if (!cancelled) {
          setSearchResults(res);
        }
      } catch {
        if (!cancelled) {
          setSearchResults([]);
        }
      } finally {
        if (!cancelled) {
          setSearchingProducts(false);
        }
      }
    }, 150);

    return () => {
      cancelled = true;
      window.clearTimeout(timer);
    };
  }, [searchText]);

  const handleSelectProduct = (product: ProductQuickSearchDto) => {
    const existing = lines.find((l) => l.productId === product.id);
    if (existing) {
      message.info(`Sản phẩm ${product.sku} đã có trong danh sách kiểm kê.`);
      setSearchText('');
      return;
    }

    const avgCost = product.currentAvgCost ?? 0;
    setLines((prev) => [
      ...prev,
      {
        rowKey: `${product.id}-${Date.now()}`,
        productId: product.id,
        sku: product.sku,
        name: product.name,
        unitName: product.unitName,
        systemQty: product.currentStock,
        actualQty: product.currentStock,
        defaultAvgCost: avgCost,
        unitCost: avgCost,
        notes: '',
      },
    ]);
    setSearchText('');
  };

  const updateLine = (rowKey: string, patch: Partial<StocktakeEditorLine>) => {
    setLines((prev) =>
      prev.map((l) => (l.rowKey === rowKey ? { ...l, ...patch } : l)),
    );
  };

  const summary = useMemo(() => {
    let increaseQty = 0;
    let decreaseQty = 0;
    let increaseValue = 0;
    let decreaseValue = 0;
    let changedItems = 0;

    for (const line of lines) {
      const variance = Number((line.actualQty - line.systemQty).toFixed(4));
      if (variance !== 0) {
        changedItems++;
      }
      if (variance > 0) {
        increaseQty = Number((increaseQty + variance).toFixed(4));
        increaseValue = roundMoney(increaseValue + variance * line.unitCost);
      } else if (variance < 0) {
        const absVar = Math.abs(variance);
        decreaseQty = Number((decreaseQty + absVar).toFixed(4));
        decreaseValue = roundMoney(decreaseValue + absVar * line.defaultAvgCost);
      }
    }

    return {
      totalItems: lines.length,
      changedItems,
      increaseQty,
      decreaseQty,
      increaseValue,
      decreaseValue,
      netVarianceValue: roundMoney(increaseValue - decreaseValue),
    };
  }, [lines]);

  const buildPayload = (): SaveStocktakeRequest | null => {
    if (lines.length === 0) {
      message.warning('Vui lòng thêm ít nhất 1 sản phẩm vào phiếu kiểm kê.');
      return null;
    }

    return {
      stocktakeDate: stocktakeDate.toISOString(),
      notes: notes.trim() || null,
      items: lines.map((l) => {
        const variance = Number((l.actualQty - l.systemQty).toFixed(4));
        return {
          productId: l.productId,
          actualQty: l.actualQty,
          unitCost: variance > 0 && l.unitCostTouched ? l.unitCost : undefined,
          notes: l.notes.trim() || null,
        };
      }),
    };
  };

  const invalidateAll = () => {
    void queryClient.invalidateQueries({ queryKey: ['stocktakes'] });
    void queryClient.invalidateQueries({ queryKey: ['stocktake-detail'] });
    void queryClient.invalidateQueries({ queryKey: ['products'] });
    void queryClient.invalidateQueries({ queryKey: ['products-quick-search'] });
    void queryClient.invalidateQueries({ queryKey: ['inventory-summary-report'] });
    void queryClient.invalidateQueries({ queryKey: ['product-stock-card'] });
  };

  const saveDraftMutation = useMutation({
    mutationFn: (payload: SaveStocktakeRequest) =>
      isEditing
        ? apiEndpoints.updateStocktakeDraft(id!, payload)
        : apiEndpoints.createStocktakeDraft(payload),
    onSuccess: (res) => {
      invalidateAll();
      message.success(`Đã lưu phiếu tạm ${res.code}.`);
      navigate('/stocktakes');
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const completeMutation = useMutation({
    mutationFn: (payload: SaveStocktakeRequest) =>
      isEditing
        ? apiEndpoints.updateAndCompleteStocktake(id!, payload)
        : apiEndpoints.createAndCompleteStocktake(payload),
    onSuccess: (res) => {
      invalidateAll();
      message.success(`Đã hoàn thành phiếu kiểm kê ${res.code} và cân bằng tồn kho.`);
      navigate('/stocktakes');
    },
    onError: (err) => message.error(getApiErrorMessage(err)),
  });

  const columns: ColumnsType<StocktakeEditorLine> = [
    {
      title: 'STT',
      key: 'index',
      width: 50,
      align: 'center',
      render: (_: unknown, __: StocktakeEditorLine, idx: number) => (
        <span className="text-xs text-slate-500">{idx + 1}</span>
      ),
    },
    {
      title: 'Hàng hóa',
      key: 'product',
      width: 240,
      render: (_: unknown, row) => (
        <div>
          <div className="font-semibold text-xs text-slate-900">
            <span className="text-[#0070F4] mr-1.5">{row.sku}</span>
            {row.name}
          </div>
          <div className="text-[11px] text-slate-500">ĐVT: {row.unitName}</div>
        </div>
      ),
    },
    {
      title: <div className="text-right">Tồn sổ sách</div>,
      dataIndex: 'systemQty',
      key: 'systemQty',
      width: 105,
      align: 'right',
      render: (v: number) => (
        <span className="tabular-nums font-medium text-slate-700">{formatQty(v)}</span>
      ),
    },
    {
      title: <div className="text-right">Tồn thực tế</div>,
      key: 'actualQty',
      width: 130,
      align: 'right',
      render: (_: unknown, row) => (
        <InputNumber<number>
          size="small"
          min={0}
          precision={4}
          value={row.actualQty}
          onChange={(val) => updateLine(row.rowKey, { actualQty: val ?? 0 })}
          className="w-full tabular-nums"
        />
      ),
    },
    {
      title: <div className="text-right">Chênh lệch</div>,
      key: 'variance',
      width: 115,
      align: 'right',
      render: (_: unknown, row) => {
        const variance = Number((row.actualQty - row.systemQty).toFixed(4));
        if (variance > 0) {
          return <Tag color="green" className="m-0 tabular-nums">+{formatQty(variance)}</Tag>;
        }
        if (variance < 0) {
          return <Tag color="orange" className="m-0 tabular-nums">{formatQty(variance)}</Tag>;
        }
        return <Tag className="m-0 tabular-nums">0</Tag>;
      },
    },
    ...(canViewCost
      ? ([
          {
            title: (
              <div className="text-right">
                Đơn giá vốn{' '}
                <Tooltip title="Giảm kho xuất theo MAC hiện tại; tăng kho mặc định lấy MAC hiện tại để giữ nguyên MAC hoặc nhập đơn giá lô thừa.">
                  <InfoCircleOutlined className="text-slate-400" />
                </Tooltip>
              </div>
            ),
            key: 'unitCost',
            width: 145,
            align: 'right',
            render: (_: unknown, row) => {
              const variance = Number((row.actualQty - row.systemQty).toFixed(4));
              if (variance > 0) {
                return (
                  <CurrencyInput
                    size="small"
                    value={row.unitCost}
                    onChange={(val) =>
                      updateLine(row.rowKey, { unitCost: val ?? 0, unitCostTouched: true })
                    }
                  />
                );
              }
              return (
                <span className="tabular-nums text-xs text-slate-600">
                  {formatUnitPrice(row.defaultAvgCost)}
                </span>
              );
            },
          },
          {
            title: <div className="text-right">Giá trị lệch</div>,
            key: 'varianceValue',
            width: 130,
            align: 'right',
            render: (_: unknown, row) => {
              const variance = Number((row.actualQty - row.systemQty).toFixed(4));
              const unitCost = variance > 0 ? row.unitCost : row.defaultAvgCost;
              const val = roundMoney(variance * unitCost);
              if (val > 0) {
                return <span className="tabular-nums font-semibold text-emerald-700">+{formatVnd(val)}</span>;
              }
              if (val < 0) {
                return <span className="tabular-nums font-semibold text-amber-700">{formatVnd(val)}</span>;
              }
              return <span className="tabular-nums text-slate-400">0 ₫</span>;
            },
          },
        ] as ColumnsType<StocktakeEditorLine>)
      : []),
    {
      title: 'Ghi chú dòng',
      key: 'notes',
      width: 180,
      render: (_: unknown, row) => (
        <Input
          size="small"
          value={row.notes}
          placeholder="Hao hụt, vỡ, dư kiểm kê..."
          onChange={(e) => updateLine(row.rowKey, { notes: e.target.value })}
        />
      ),
    },
    {
      title: '',
      key: 'actions',
      width: 45,
      align: 'center',
      render: (_: unknown, row) => (
        <Button
          size="small"
          type="text"
          danger
          icon={<DeleteOutlined />}
          onClick={() => setLines((prev) => prev.filter((l) => l.rowKey !== row.rowKey))}
        />
      ),
    },
  ];

  if (isEditing && draftQuery.isLoading) {
    return (
      <div className="py-16 flex justify-center">
        <Spin size="large" tip="Đang tải phiếu kiểm kê..." />
      </div>
    );
  }

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3 bg-white border border-slate-200 rounded-md px-4 py-3">
        <div className="flex items-center gap-3">
          <Button
            size="small"
            icon={<ArrowLeftOutlined />}
            onClick={() => navigate('/stocktakes')}
          >
            Quay lại
          </Button>
          <div>
            <h1 className="text-base font-bold text-slate-900 m-0">
              {isEditing
                ? `Sửa phiếu kiểm kê ${draftQuery.data?.code ?? ''}`
                : 'Lập phiếu kiểm kê kho'}
            </h1>
            <div className="text-xs text-slate-500">
              Nhập tồn kho thực tế kiểm đếm để cân bằng sổ kho và cập nhật giá vốn MAC tự động.
            </div>
          </div>
        </div>
      </div>

      <div className="grid grid-cols-1 lg:grid-cols-12 gap-4 items-start">
        <div className="lg:col-span-9 space-y-3">
          <Card size="small" className="border-slate-200">
            <AutoComplete
              value={searchText}
              onChange={setSearchText}
              onSelect={(_val, option) => {
                const selected = searchResults.find((p) => p.id === option.key);
                if (selected) {
                  handleSelectProduct(selected);
                }
              }}
              options={searchResults.map((p) => ({
                key: p.id,
                value: p.id,
                label: (
                  <div className="flex items-center justify-between gap-2 text-xs py-0.5">
                    <div>
                      <span className="font-semibold text-[#0070F4] mr-1.5">{p.sku}</span>
                      <span className="text-slate-900">{p.name}</span>
                    </div>
                    <div className="text-slate-500 tabular-nums shrink-0">
                      Tồn: <strong>{formatQty(p.currentStock)}</strong> {p.unitName}
                    </div>
                  </div>
                ),
              }))}
              className="w-full"
              notFoundContent={
                searchingProducts ? 'Đang tìm...' : searchText.trim() ? 'Không tìm thấy sản phẩm.' : null
              }
            >
              <Input
                ref={searchInputRef}
                prefix={<SearchOutlined className="text-slate-400" />}
                placeholder="Tìm nhanh hàng hóa theo SKU, mã vạch hoặc tên sản phẩm (F3)..."
                allowClear
              />
            </AutoComplete>
          </Card>

          <Card size="small" className="border-slate-200">
            <Table<StocktakeEditorLine>
              size="small"
              bordered
              rowKey="rowKey"
              pagination={false}
              columns={columns}
              dataSource={lines}
              scroll={{ x: canViewCost ? 1020 : 760 }}
              locale={{ emptyText: 'Chưa có sản phẩm nào. Dùng ô tìm kiếm phía trên (F3) để thêm hàng kiểm kê.' }}
              className="findesk-compact-table"
            />
          </Card>

          <Alert
            type="info"
            showIcon
            className="text-xs"
            message="Lưu ý quy tắc giá vốn bình quân gia quyền (MAC)"
            description="Nếu có phát sinh bán/nhập hàng khác xen kẽ trước khi bấm Cân bằng kho, máy chủ sẽ tự động lấy tồn sổ sách chính xác tại thời điểm kiểm kê để tính lại chênh lệch và tái tính MAC."
          />
        </div>

        <div className="lg:col-span-3 space-y-3">
          <Card size="small" title="Thông tin phiếu kiểm kê" className="border-slate-200">
            <div className="space-y-3 text-xs">
              <div>
                <div className="font-semibold text-slate-700 mb-1">Thời điểm kiểm kê</div>
                <DatePicker
                  showTime
                  format="DD/MM/YYYY HH:mm"
                  value={stocktakeDate}
                  onChange={(d) => d && setStocktakeDate(d)}
                  className="w-full"
                />
              </div>

              <div>
                <div className="font-semibold text-slate-700 mb-1">Ghi chú phiếu</div>
                <Input.TextArea
                  rows={3}
                  value={notes}
                  onChange={(e) => setNotes(e.target.value)}
                  placeholder="VD: Kiểm kê cuối tháng kho chính..."
                />
              </div>

              <Divider className="my-2" />

              <div className="space-y-1.5">
                <div className="flex justify-between">
                  <span className="text-slate-600">Tổng mặt hàng:</span>
                  <strong className="tabular-nums">{summary.totalItems}</strong>
                </div>
                <div className="flex justify-between">
                  <span className="text-slate-600">Mặt hàng lệch kho:</span>
                  <strong className="tabular-nums text-[#0070F4]">{summary.changedItems}</strong>
                </div>
                <div className="flex justify-between">
                  <span className="text-slate-600">Tổng SL tăng (+):</span>
                  <strong className="tabular-nums text-emerald-700">+{formatQty(summary.increaseQty)}</strong>
                </div>
                <div className="flex justify-between">
                  <span className="text-slate-600">Tổng SL giảm (-):</span>
                  <strong className="tabular-nums text-amber-700">-{formatQty(summary.decreaseQty)}</strong>
                </div>
                {canViewCost && (
                  <>
                    <Divider className="my-1.5" />
                    <div className="flex justify-between">
                      <span className="text-slate-600">Giá trị tăng:</span>
                      <span className="tabular-nums text-emerald-700">+{formatVnd(summary.increaseValue)}</span>
                    </div>
                    <div className="flex justify-between">
                      <span className="text-slate-600">Giá trị giảm:</span>
                      <span className="tabular-nums text-amber-700">-{formatVnd(summary.decreaseValue)}</span>
                    </div>
                    <div className="flex justify-between font-bold text-slate-900 pt-1">
                      <span>Chênh lệch ròng:</span>
                      <span className="tabular-nums text-[#0070F4]">
                        {formatVnd(summary.netVarianceValue)}
                      </span>
                    </div>
                  </>
                )}
              </div>

              <Divider className="my-2" />

              <div className="space-y-2">
                <Button
                  type="primary"
                  block
                  icon={<CheckOutlined />}
                  loading={completeMutation.isPending}
                  disabled={lines.length === 0 || saveDraftMutation.isPending}
                  onClick={() => {
                    const payload = buildPayload();
                    if (payload) completeMutation.mutate(payload);
                  }}
                >
                  Hoàn thành & Cân bằng kho
                </Button>
                <Button
                  block
                  icon={<SaveOutlined />}
                  loading={saveDraftMutation.isPending}
                  disabled={lines.length === 0 || completeMutation.isPending}
                  onClick={() => {
                    const payload = buildPayload();
                    if (payload) saveDraftMutation.mutate(payload);
                  }}
                >
                  Lưu phiếu tạm
                </Button>
              </div>
            </div>
          </Card>
        </div>
      </div>
    </div>
  );
}
