import { useNavigate } from 'react-router-dom';
import { Button, Card, Tag } from 'antd';
import { ArrowLeftOutlined } from '@ant-design/icons';

interface ModulePlaceholderPageProps {
  title: string;
  sprintLabel: string;
  description: string;
}

export function ModulePlaceholderPage({
  title,
  sprintLabel,
  description,
}: ModulePlaceholderPageProps) {
  const navigate = useNavigate();

  return (
    <Card className="border-slate-200 max-w-2xl">
      <div className="space-y-3">
        <div className="flex items-center gap-2">
          <Tag color="blue" className="m-0">
            {sprintLabel}
          </Tag>
          <h1 className="text-lg font-semibold text-slate-900 m-0">{title}</h1>
        </div>
        <p className="text-sm text-slate-600 m-0">{description}</p>
        <div className="pt-2">
          <Button icon={<ArrowLeftOutlined />} onClick={() => navigate('/')}>
            Quay về Tổng quan
          </Button>
        </div>
      </div>
    </Card>
  );
}
