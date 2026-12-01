import { useState } from 'react';
import { Button, Drawer } from 'antd';
import { FilterOutlined, ReloadOutlined } from '@ant-design/icons';

export interface LeftFilterSidebarProps {
  title?: string;
  onReset?: () => void;
  children: React.ReactNode;
}

/**
 * Cột bộ lọc trái cố định 240px theo bố cục quản lý KiotViet.
 * Tự động chuyển thành Drawer trên màn hình nhỏ (< lg).
 */
export function LeftFilterSidebar({
  title = 'Bộ lọc tìm kiếm',
  onReset,
  children,
}: LeftFilterSidebarProps) {
  const [mobileOpen, setMobileOpen] = useState(false);

  const content = (
    <div className="space-y-4">
      <div className="flex items-center justify-between border-b border-slate-200 pb-2.5">
        <span className="text-[13px] font-semibold text-slate-800 uppercase tracking-wide">
          {title}
        </span>
        {onReset && (
          <Button
            type="link"
            size="small"
            icon={<ReloadOutlined />}
            onClick={onReset}
            className="px-0 text-xs"
          >
            Đặt lại
          </Button>
        )}
      </div>
      <div className="space-y-3.5">{children}</div>
    </div>
  );

  return (
    <>
      <aside className="hidden lg:block w-[240px] shrink-0">
        <div className="bg-white border border-slate-200 rounded-md p-3.5 sticky top-4">
          {content}
        </div>
      </aside>

      <div className="lg:hidden mb-3">
        <Button icon={<FilterOutlined />} onClick={() => setMobileOpen(true)}>
          {title}
        </Button>
        <Drawer
          title={title}
          placement="left"
          width={280}
          open={mobileOpen}
          onClose={() => setMobileOpen(false)}
        >
          {content}
        </Drawer>
      </div>
    </>
  );
}
