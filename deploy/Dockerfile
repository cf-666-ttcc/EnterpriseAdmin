# ==============================================================================
# 生产多阶段构建 Dockerfile（React 前端 + ASP.NET Core Web API 同源托管）
# 说明：
# - 当前工程目标框架为 net9.0（匹配本机 .NET SDK 9.0.300）。
# - 升级至 .NET 10 LTS 时，将 sdk:9.0 / aspnet:9.0 替换为 sdk:10.0 / aspnet:10.0。
# - 生产数据库迁移应作为独立发布步骤执行，不在容器启动时自动迁移。
# 构建命令（在仓库根目录执行）：
#   docker build -f deploy/Dockerfile -t enterprise-admin:local .
# ==============================================================================

# ------------------------------------------------------------------------------
# Stage 1: 构建前端静态产物 (React + TypeScript + Vite)
# ------------------------------------------------------------------------------
FROM node:24-alpine AS web-build
WORKDIR /src/web

# 优先复制包声明与锁文件以利用层缓存，并从锁文件确定性安装
COPY src/web/package.json src/web/package-lock.json* ./
RUN if [ -f package-lock.json ]; then npm ci; else npm install; fi

COPY src/web/ ./
RUN npm run build

# ------------------------------------------------------------------------------
# Stage 2: 编译并发布后端 API (ASP.NET Core)
# ------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS api-build
WORKDIR /src

COPY EnterpriseAdmin.sln ./
COPY src/server/EnterpriseAdmin.Api/EnterpriseAdmin.Api.csproj src/server/EnterpriseAdmin.Api/
RUN dotnet restore src/server/EnterpriseAdmin.Api/EnterpriseAdmin.Api.csproj

COPY src/server/EnterpriseAdmin.Api/ src/server/EnterpriseAdmin.Api/
RUN dotnet publish src/server/EnterpriseAdmin.Api/EnterpriseAdmin.Api.csproj \
    -c Release \
    -o /app/publish \
    --no-restore

# ------------------------------------------------------------------------------
# Stage 3: 最小权限运行时镜像（同源托管 wwwroot 与 /api/v1）
# ------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
WORKDIR /app

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://+:8080 \
    DOTNET_EnableDiagnostics=0 \
    Storage__LocalPath=/app/data/private-files \
    DataProtection__KeysDirectory=/app/data/dataprotection-keys

# 复制后端发布产物与前端同源静态文件
COPY --from=api-build /app/publish ./
COPY --from=web-build /src/web/dist ./wwwroot

# 安装健康探针所需的 curl，并预创建私有文件与 Data Protection 密钥挂载目录（非 root 最小权限）
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /app/data/private-files /app/data/dataprotection-keys \
    && chown -R $APP_UID:$APP_UID /app/data

# 使用非 root 最小权限运行账户
USER $APP_UID

EXPOSE 8080

# 存活探针仅检查进程存活；就绪探针 /health/ready 由编排平台（K8s/Docker）独立配置
HEALTHCHECK --interval=30s --timeout=5s --start-period=15s --retries=3 \
    CMD curl -fsS http://127.0.0.1:8080/health/live || exit 1

ENTRYPOINT ["dotnet", "EnterpriseAdmin.Api.dll"]
