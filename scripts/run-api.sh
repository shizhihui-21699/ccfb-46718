#!/usr/bin/env bash
# 启动配镜下单系统 API（同时托管 wwwroot 原生 JS 页面）。
# 打开 http://localhost:5080/ 即可使用；订单数据写入 ./App_Data/orders.json。
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
export OPTICAL_DATA_DIR="$ROOT/App_Data"
cd "$ROOT"
exec dotnet run --project "$ROOT/src/OpticalShop.Api"
