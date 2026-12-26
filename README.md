# Subnetly 0.1.0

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

- 在「添加子网」中填写 CIDR，例如 192.168.1.0/24。输入主机地址时自动归一到网段。填写分组名称可归类，编辑分组字段可移动子网。同一分组中 CIDR 唯一。可选 VLAN ID 为 1–4094。
- 矩阵数字为 IP 最后一段。悬停查看详情，双击编辑，右键复制、编辑或释放。释放会清除这条地址记录的所有字段。网关由子网配置决定，默认计为预留，修改网关请编辑子网。
- 常规网段排除网络和广播地址。/31 两端均可用，/32 只有一个可用地址。利用率为非空闲地址与网关去重后占可用地址的比例。
- 每页最多 256 个地址。输入页码后回车跳转。输入完整 IP 自动定位，关键词和状态即时筛选当前页。按 Enter 或「查找下页」循环定位其他页中符合条件的已存记录。
- macOS 使用 ⌘，Windows 和 Linux 使用 Ctrl。配合 N 新建子网、O 打开文件、F 聚焦搜索。Esc 关闭对话框。
- 设置中可切换系统、浅色和深色主题，语言支持 English、简体中文、繁體中文（香港、台灣）。保存即生效。

## 数据文件

默认数据库 Subnetly.subnetly 和偏好 settings.json 位于系统 LocalApplicationData 下的 Subnetly 目录。macOS 路径为 ~/Library/Application Support/Subnetly。将鼠标悬停在文件按钮上可查看当前路径。下次启动自动重开上一次的文件。

文件菜单可新建或打开独立数据库。备份包含所有分组、子网和地址记录。恢复时先选备份，再选择一个未使用的新文件名，完成后自动打开副本。

选中子网，使用「文件 → 导出 Excel (.xlsx)」或「文件 → 导出 CSV」。两种格式均导出当前子网全部已保存的地址记录，包含其他分页，忽略当前搜索和筛选条件。Excel 表头和状态跟随界面语言，首行冻结，支持列筛选。CSV 适合重新导入。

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
dotnet publish src/Subnetly -c Release -r win-x64 --self-contained true -o artifacts/0.1.0/win-x64
```

| 目标目录（artifacts/0.1.0/ 下） | 入口 |
| --- | --- |
| osx-arm64、osx-x64 | Subnetly.app |
| win-arm64、win-x64 | Subnetly.exe |
| linux-arm64、linux-x64 | ./Subnetly |

复制完整目标目录，无需额外安装 .NET Runtime。在 macOS 构建时脚本使用本地 ad hoc 签名，公开分发前另行完成 Developer ID 签名与公证。

发布脚本按项目版本生成目录。所有指定平台构建通过后，脚本替换对应平台的旧产物并清理以前由该脚本生成的同平台版本。请将数据文件保存在发布目录之外。
