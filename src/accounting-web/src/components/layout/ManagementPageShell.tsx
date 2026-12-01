import { LeftFilterSidebar } from './LeftFilterSidebar';

export interface ManagementPageShellProps {
  title: string;
  subtitle?: string;
  headerExtra?: React.ReactNode;
  filterTitle?: string;
  filters?: React.ReactNode;
  onResetFilters?: () => void;
  toolbar?: React.ReactNode;
  children: React.ReactNode;
}

export function ManagementPageShell({
  title,
  subtitle,
  headerExtra,
  filterTitle = 'Bộ lọc',
  filters,
  onResetFilters,
  toolbar,
  children,
}: ManagementPageShellProps) {
  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div>
          <h1 className="text-lg font-semibold text-slate-900 m-0">{title}</h1>
          {subtitle && (
            <p className="text-xs text-slate-500 m-0 mt-0.5">{subtitle}</p>
          )}
        </div>
        {headerExtra && <div className="shrink-0">{headerExtra}</div>}
      </div>

      <div className="flex flex-col lg:flex-row items-start gap-4">
        {filters && (
          <LeftFilterSidebar title={filterTitle} onReset={onResetFilters}>
            {filters}
          </LeftFilterSidebar>
        )}

        <div className="flex-1 min-w-0 w-full space-y-3">
          {toolbar}
          {children}
        </div>
      </div>
    </div>
  );
}
