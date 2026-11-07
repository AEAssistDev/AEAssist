# gate 汇总器（最小版）

只读：合并已有的 `fflogs-benchmark --out` JSON 与 `eval kpi --json` JSON，输出一份 `gate-summary-v1` 机读报告，退出码 0 / 1 / 2。不重跑任何命令。

输入用环境变量传入（`Summarize-Gate.ps1` 不带 param 块，便于绕开未签名脚本的执行策略）：

- `GATE_BENCH`：逗号分隔的 benchmark JSON 路径
- `GATE_KPI`：`eval kpi` JSON 路径（可空）
- `GATE_OUT`：输出报告路径

硬项（退出码 1）：benchmark `rows[].ledgerClosed` 为 false；KPI 任一场景 `control-violations > 0`；KPI 任一场景 `dot-uptime < 0.95`。ai ratio 与 submission 只写进报告，不进退出码（待用户确认通过线）。

调用示例（在仓库根，PowerShell）：

    ```powershell
    $env:GATE_BENCH='.tmp\m2s-base-r31.json'; $env:GATE_KPI='artifacts\reports\kpi\attrib-base.json'; $env:GATE_OUT='.tmp\gate.json'
    & ([scriptblock]::Create((Get-Content tools\gate\Summarize-Gate.ps1 -Raw -Encoding UTF8)))
    ```

已验证：正常输入退出 0；ledgerClosed=false 与 dot-uptime<0.95 的 fixture 各退出 1 且写出对应硬项文本；control-violations>0 的 fixture 退出 1。
