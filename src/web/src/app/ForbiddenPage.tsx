import React from 'react';
import { Button, Result } from 'antd';
import { PageContainer } from '@ant-design/pro-components/layout';
import { useNavigate } from 'react-router-dom';

export const ForbiddenPage: React.FC = () => {
  const navigate = useNavigate();

  return (
    <PageContainer title={false}>
      <Result
        status="403"
        title="403"
        subTitle="抱歉，您没有权限访问此页面。"
        extra={
          <Button type="primary" onClick={() => navigate('/')}>
            返回工作台
          </Button>
        }
      />
    </PageContainer>
  );
};
