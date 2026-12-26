# Subnetly 0.3.0

A lightweight, modern IP address management tool.

**Simplify your address space.** · Powered by Kirin

## 开发与启动

安装 .NET 10 SDK，使用 Git 克隆仓库后进入项目根目录。首次还原需连接 NuGet。应用运行时使用本地 SQLite，可离线工作。

```sh
dotnet restore
dotnet run --project src/Subnetly
dotnet test
```

项目使用 C# 14、Avalonia 11、CommunityToolkit.Mvvm 和 Microsoft.Data.Sqlite。xUnit 测试包含 Avalonia Headless 界面交互。Linux 需要图形桌面、X11 或 XWayland、系统字体、fontconfig 和 glibc。

## 操作

- 在「添加子网」中填写 CIDR，例如 192.168.1.0/24。输入主机地址时自动归一到网段。从下拉框选择现有分组或选择「新建分组」。拖动左侧六点手柄可调整分组或同一组内的子网顺序。右键分组或子网可重命名、上移或下移，手动顺序随文件保存。左栏可按组名、子网、VLAN 筛选，也能按名称或网络地址排序。同一分组中 CIDR 唯一。可选 VLAN ID 为 1–4094。
- 矩阵数字为 IP 最后一段。悬停查看详情，双击编辑，右键复制、编辑或释放。释放会清除这条地址记录的所有字段。网关由子网配置决定，默认计为预留，修改网关请编辑子网。
- 常规网段排除网络和广播地址。/31 两端均可用，/32 只有一个可用地址。利用率为非空闲地址与网关去重后占可用地址的比例。
- 每页最多 256 个地址。输入页码后回车跳转。输入完整 IP 自动定位，关键词和状态即时筛选当前页。按 Enter 或「查找下页」循环定位其他页中符合条件的已存记录。
- macOS 使用 ⌘，Windows 和 Linux 使用 Ctrl。配合 N 新建子网、O 打开文件、F 聚焦搜索。Esc 关闭对话框。
- 设置中可切换系统、浅色和深色主题，语言支持 English、简体中文、繁體中文（香港、台灣）。保存即生效。

## 表格

拖动表头边界调整宽度。固定列数从左往右计数，默认 1，选 0 可取消固定。在表格上方选择列并输入筛选词，可与当前页搜索和状态筛选组合。按 Shift 连选，按 ⌘ 或 Ctrl 加选。点击「释放所选」并确认后清除当前页选中地址的已存记录，可一次撤销。网关仍由子网配置管理。

「文件 → 关闭文件」会断开当前数据库，窗口保持打开。下次启动仍停留在未打开文件状态。

## 工具箱与快捷键

- 「工具箱 → 自定义参数」新增字段。选项留空可输入自由文本，例如管理 IP、绑定 MAC。每行填写一个选项可创建下拉清单，例如设备类型。参数对整个文件生效。
- 地址编辑器包含交换机端口。标准 MAC、无分隔符、横线分隔或四位点分写法统一显示为 `AA:BB:CC:DD:EE:FF`。无法识别的旧数据保留原值。
- 「工具箱 → 本机网络探测」选择已连接的 IPv4 接口，查看掩码、网关和 DNS。点击「探测设备」后使用 Bonjour 和系统邻居表，并对已知邻居尝试 ICMP 和反向 DNS。未公告服务且不在邻居缓存中的设备可能缺席，缓存也可能包含离线设备。勾选结果后选择同网段的目标子网或添加子网。已有记录保留原状态（空闲改为已分配）、非空主机名、MAC、端口和自定义值。
- 两个弧形箭头操作当前文件的历史，最多保留 20 步，大型文件会缩短历史。关闭或切换文件时清空历史。文本框内优先撤销文本编辑。

下表的修饰键在 macOS 上为 ⌘，Windows 和 Linux 上为 Ctrl。菜单项旁也会显示对应按键。

| 同时按住修饰键 | 操作 |
| --- | --- |
| N / Shift+N / O | 添加子网 / 新建文件 / 打开文件 |
| W | 关闭文件 |
| S / F | 保存编辑 / 查找地址 |
| Z / Shift+Z | 撤销 / 重做 |
| 1 / 2 | 矩阵 / 表格 |
| I / E | 导入 / 导出 Excel |
| Shift+I / Shift+E | 导入 / 导出 CSV |
| K / Shift+D / 逗号 | 计算器 / 本机网络探测 / 设置 |

## 数据文件

默认数据库 Subnetly.subnetly 和偏好 settings.json 位于系统 LocalApplicationData 下的 Subnetly 目录。macOS 路径为 ~/Library/Application Support/Subnetly。将鼠标悬停在文件按钮上可查看当前路径。下次启动自动重开上一次的文件。

文件菜单可新建或打开独立数据库。

旧版数据库首次打开会升级表结构。需要继续用旧版编辑时，请提前保留旧文件副本。备份会保存整个数据库。恢复为新文件会复制备份并打开新副本，保留原数据库和备份。

### Excel 与 CSV

- 「文件 → 导出全部子网到 Excel」将整个文件写入一个 .xlsx。每个子网对应一个工作表，含分组、名称、CIDR、网关、VLAN、备注以及所有已保存地址。最后一张表每列一个参数，供自选字段下拉使用。要重新导入，请保留前两行、固定列顺序和最后的参数表。
- 「文件 → 导入 Excel」读取 .xls 或 .xlsx。预览后另存为新的 .subnetly，保留当前文件。对外部清单按常见中英文表头识别，包括绑定 IP、绑定 MAC、例外设备 IP、计算机名、端口和备注。其他命名列作为自定义参数。名称以「清单」或「清單」结尾的表按第一列提取选项。
- 外部表默认按工作表分组。缺少网段时默认自动聚合，同组内相邻的稀疏地址合并为 /18 至 /24 范围内的网段。取消自动合并可以指定固定前缀。推断仅供整理清单，实际掩码请以网络配置为准。推断出的网络或广播地址以 /32 保留。重复地址分入带序号的组。未识别 IP 表头的表会忽略，已识别表中的无效地址行会跳过，请核对预览计数。Excel 仅转换地址数据，不保留源表公式、样式和合并单元格。
- CSV 文件名默认形如 `Subnetly-111.241.112.0-24.csv`，只操作当前子网。原五列以外的端口、附加字段保留在数据库中。

CSV 仅导入导出当前子网的实际记录，使用 UTF-8 和以下固定列名。

```csv
IP Address,Hostname,MAC Address,Status,Description
```

状态使用 Available、Assigned、Reserved、DHCP。导入按 IP 更新，重复 IP 以最后一行优先，未列出的记录保持原样。空闲且无其他信息的行会释放该 IP。格式或范围错误将回滚整个批次。批量更新前可先备份。

## 自包含发布

在 macOS、Linux 或 Windows Git Bash 下运行。脚本支持从 macOS 交叉发布 Windows 和 Linux。

```sh
./scripts/build.sh
./scripts/publish.sh
# 也可指定一个或多个目标
./scripts/publish.sh win-x64 linux-arm64
```

在 Windows PowerShell 中也可直接运行以下命令。

```powershell
dotnet publish src/Subnetly -c Release -r win-x64 --self-contained true -o artifacts/0.3.0/win-x64
```

| 目标目录（artifacts/0.3.0/ 下） | 入口 |
| --- | --- |
| osx-arm64、osx-x64 | Subnetly.app |
| win-arm64、win-x64 | Subnetly.exe |
| linux-arm64、linux-x64 | ./Subnetly |

复制完整目标目录，无需额外安装 .NET Runtime。在 macOS 构建时脚本使用本地 ad hoc 签名，公开分发前另行完成 Developer ID 签名与公证。

发布脚本按项目版本生成目录。所有指定平台构建通过后，脚本替换对应平台的旧产物并清理以前由该脚本生成的同平台版本。请将数据文件保存在发布目录之外。
