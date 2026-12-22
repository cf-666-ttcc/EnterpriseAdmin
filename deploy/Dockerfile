# ==============================================================================
# 生产多阶段构建 Dockerfile（React 前端 + ASP.NET Core Web API 同源托管）
# 说明：
# - API 构建和运行镜像均使用 .NET 10 LTS。
# - 生产数据库迁移应作为独立发布步骤执行，不在容器启动时自动迁移。
# - 默认构建含示例模块（Full）；框架版需显式传入 INCLUDE_EXAMPLE_MODULES=false。
# - 默认 Node 基础镜像为 Docker Hub 官方 node:24-alpine；受网络限制时可显式传入 NODE_IMAGE。
# 构建命令（在仓库根目录执行）：
#   默认构建（Full）:      docker build -f deploy/Dockerfile -t enterprise-admin:local .
#   框架版（无示例）:       docker build -f deploy/Dockerfile --build-arg INCLUDE_EXAMPLE_MODULES=false -t enterprise-admin:framework .
#   显式切换 Node 镜像源:   docker build -f deploy/Dockerfile --build-arg NODE_IMAGE=public.ecr.aws/docker/library/node:24-alpine -t enterprise-admin:local .
# ==============================================================================

# ------------------------------------------------------------------------------
# Stage 1: 构建前端静态产物 (React + TypeScript + Vite)
# ------------------------------------------------------------------------------
ARG NODE_IMAGE=node:24-alpine
ARG INCLUDE_EXAMPLE_MODULES=true
FROM ${NODE_IMAGE} AS web-build
ARG INCLUDE_EXAMPLE_MODULES=true
WORKDIR /src/web

# 优先复制包声明与锁文件以利用层缓存，并从锁文件确定性安装
COPY src/web/package.json src/web/package-lock.json* ./
RUN if [ -f package-lock.json ]; then npm ci; else npm install; fi

COPY src/web/ ./
RUN case "${INCLUDE_EXAMPLE_MODULES}" in \
        true) npm run build && mv dist dist-out ;; \
        false) npm run build:framework && mv dist-framework dist-out ;; \
        *) echo "Unsupported INCLUDE_EXAMPLE_MODULES=${INCLUDE_EXAMPLE_MODULES} (expected true|false)" >&2; exit 1 ;; \
    esac

# ------------------------------------------------------------------------------
# Stage 2: 编译并发布后端 API (ASP.NET Core)
# ------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api-build
ARG INCLUDE_EXAMPLE_MODULES=true
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props EnterpriseAdmin.slnx nuget.config ./
COPY src/server/EnterpriseAdmin.Agents/EnterpriseAdmin.Agents.csproj src/server/EnterpriseAdmin.Agents/
COPY src/server/EnterpriseAdmin.Api/EnterpriseAdmin.Api.csproj src/server/EnterpriseAdmin.Api/
RUN dotnet restore src/server/EnterpriseAdmin.Api/EnterpriseAdmin.Api.csproj

COPY src/server/EnterpriseAdmin.Agents/ src/server/EnterpriseAdmin.Agents/
COPY src/server/EnterpriseAdmin.Api/ src/server/EnterpriseAdmin.Api/
# 将前端构建产物提前复制到 wwwroot，使 dotnet publish 通过 MapStaticAssets 生成预压缩（Brotli/Gzip）与指纹 ETag 清单
COPY --from=web-build /src/web/dist-out ./src/server/EnterpriseAdmin.Api/wwwroot
RUN case "${INCLUDE_EXAMPLE_MODULES}" in \
        true) dotnet publish src/server/EnterpriseAdmin.Api/EnterpriseAdmin.Api.csproj -c Release -o /app/publish --no-restore -p:IncludeExampleModules=true -p:MigrationSet=Full ;; \
        false) dotnet publish src/server/EnterpriseAdmin.Api/EnterpriseAdmin.Api.csproj -c Release -o /app/publish --no-restore -p:IncludeExampleModules=false -p:MigrationSet=Framework ;; \
        *) echo "Unsupported INCLUDE_EXAMPLE_MODULES=${INCLUDE_EXAMPLE_MODULES} (expected true|false)" >&2; exit 1 ;; \
    esac

# ------------------------------------------------------------------------------
# Stage 3: 最小权限运行时镜像（同源托管 wwwroot 与 /api/v1）
# ------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://+:8080 \
    DOTNET_EnableDiagnostics=0 \
    Storage__LocalPath=/app/data/private-files \
    DataProtection__KeysDirectory=/app/data/dataprotection-keys

# 复制后端发布产物（已包含预压缩的同源静态前端产物 wwwroot）
COPY --from=api-build /app/publish ./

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
