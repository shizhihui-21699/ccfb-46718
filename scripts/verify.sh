#!/usr/bin/env bash
# 一键验证：构建解决方案 → C# 自检 → Node 光学测试 → 启动 API（直接运行构建产物）→ 冒烟 + 浏览器交互检查
# 用法：./scripts/verify.sh            （含 UI 检查）
#       RUN_UI=0 ./scripts/verify.sh  （跳过 Chrome UI 检查）
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"
BASE_URL="${BASE:-http://127.0.0.1:5080}"
export OPTICAL_DATA_DIR="$ROOT/App_Data"
mkdir -p "$OPTICAL_DATA_DIR"

echo "==> [1/5] dotnet build OpticalShop.slnx"
dotnet build OpticalShop.slnx -v q

echo "==> [2/5] C# 领域自检（49 项断言）"
dotnet run --project src/OpticalShop.SelfTests --no-build

echo "==> [3/5] Node 前端光学模块测试（含 630 网格 + 300 随机往返）"
node --test web-tests/optics.test.mjs

echo "==> [4/5] 启动 API（构建产物 DLL，数据目录 ${OPTICAL_DATA_DIR}）"
DLL="$ROOT/src/OpticalShop.Api/bin/Debug/net11.0/OpticalShop.Api.dll"
ASPNETCORE_URLS="$BASE_URL" dotnet "$DLL" >"$ROOT/.api-server.log" 2>&1 &
SRV_PID=$!
cleanup() {
  kill "$SRV_PID" 2>/dev/null || true
  wait "$SRV_PID" 2>/dev/null || true
}
trap cleanup EXIT

for _ in $(seq 1 60); do
  if curl -sf "$BASE_URL/api/health" >/dev/null 2>&1; then break; fi
  sleep 1
done
if ! curl -sf "$BASE_URL/api/health" >/dev/null 2>&1; then
  echo "API 启动失败，日志："
  cat "$ROOT/.api-server.log"
  exit 1
fi
echo "    API 已就绪：$BASE_URL"

echo "==> [5/5] 端到端冒烟（24 项 HTTP 断言）"
BASE="$BASE_URL" node scripts/smoke.mjs

if [ "${RUN_UI:-1}" = "1" ]; then
  echo "==> 附加：Chrome CDP 真实浏览器交互检查"
  pkill -f "chrome-ui-check-profile" 2>/dev/null || true
  sleep 1
  BASE="$BASE_URL" node scripts/ui-check.mjs
fi

echo ""
echo "✅ 全部验证通过。启动服务请运行：./scripts/run-api.sh 然后打开 $BASE_URL/"
