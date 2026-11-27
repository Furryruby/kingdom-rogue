# BepInEx 生成 interop 失败的修复（Cpp2IL 空引用）

## 症状
新电脑上首次启动游戏，`BepInEx\LogOutput.log` 报错后游戏不加载任何插件，`BepInEx\interop\` 为空：

```
Failed to generate Il2Cpp interop assemblies: ... Failed to process type AndroidManager+<_InitiateSignIn>d__21_Server ...
 ---> System.NullReferenceException
   at LibCpp2IL.Metadata.Il2CppPropertyDefinition.get_RawPropertyType()
```

原因：Cpp2IL 的已知缺陷（[SamboyCoding/Cpp2IL#471](https://github.com/SamboyCoding/Cpp2IL/issues/471)，BepInEx [#1117](https://github.com/BepInEx/BepInEx/issues/1117)），某些编译器生成类型里的属性既没有 getter 也没有 setter，Cpp2IL 没做空值检查就崩了。
be.752 和 be.793 都有这个问题（实测 2026-11-24，游戏 buildid 25774160 / Unity 6000.0.66f2，Steam 校验文件无损坏）。

## 修复
用打过补丁的 `Cpp2IL.Core.dll` 和 `LibCpp2IL.dll` 覆盖 `<游戏目录>\BepInEx\core\` 里的同名文件，再启动游戏，interop 即可生成（约 40 秒，131 个程序集）。

- 补丁：`cpp2il-null-property.patch`（基于 Cpp2IL 提交 `558ddd9`，即 BepInEx be.793 捆绑的版本）。属性类型找不到时回退为 `object`，并给自定义特性复制加空值保护。
- 预编译产物：本目录的 `Cpp2IL.Core.dll`、`LibCpp2IL.dll`（netstandard2.0，**只适用于 be.793**）。
- 许可证（`tools\MakeRelease.ps1` 打进发布包）：`BepInEx-LICENSE.txt`（BepInEx 仓库的 LGPL-2.1 文本，be.793 发行包里不带 LICENSE）、`Cpp2IL-LICENSE.txt`（MIT）。

## 步骤
1. 安装 BepInEx **be.793** IL2CPP win-x64（[下载](https://builds.bepinex.dev/projects/bepinex_be/793/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793%2Bdbc82f0.zip)）到游戏根目录。
2. 把本目录两个 dll 复制到 `<游戏目录>\BepInEx\core\`（覆盖）。游戏必须是关闭状态，否则文件被占用。
3. 启动游戏，等 `BepInEx\interop\Assembly-CSharp.dll` 出现。
4. `dotnet build -c Release`（`src\KingdomRogue.csproj` 会自动找游戏目录，也可设环境变量 `KINGDOM_GAMEDIR`）。

## 自己重新编译补丁
```powershell
git clone https://github.com/SamboyCoding/Cpp2IL.git; cd Cpp2IL
git checkout 558ddd98642010897d54316b51fbaa7889fda093
git apply <本目录>\cpp2il-null-property.patch
# 仓库要求 SDK 9；用 SDK 8 时把 global.json 改成 8.0.100/latestMajor，并强制单目标和预览语言版本：
dotnet build Cpp2IL.Core\Cpp2IL.Core.csproj -c Release "-p:TargetFrameworks=netstandard2.0" "-p:LangVersion=preview"
```
产物在 `Cpp2IL.Core\bin\Release\netstandard2.0\`。
