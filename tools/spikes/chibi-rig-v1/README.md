# ChibiRig v1 独立浏览器样机

本目录用于 Stage 0 人偶交互评审。入口、两份数据契约、透明纹理、许可与证据位于[设计交付目录](../../../artifacts/mash-desk-kit-chibi-rig-v1-design/README.md)。运行预览只需打开交付目录里的 HTML。

## 从源码复验

构建需要 Python 3、Pillow、Kenney 作者发布的角色原包和本地 DeskDrawer-V 切图与清单。构建器先核对 ZIP 的 SHA-256，再从中读取指定 PNG 与许可。它只写入本样机的设计交付目录。[Kenney 原包下载页](https://opengameart.org/content/modular-character-pack)

从仓库根目录运行，将第一条命令的路径替换为已下载的原包。

    python tools/spikes/chibi-rig-v1/build.py "C:\path\to\Kenney_characterPack_1.zip"
    node tools/spikes/chibi-rig-v1/verify.mjs

复验使用本机 Chrome、独立临时配置和调试管道。可用环境变量 CHROME_PATH 指定兼容的 Chromium 浏览器。检查程序打开实际交付 HTML，对照磁盘数据及 PNG，派发浏览器鼠标事件，并将结果写入设计包的 verification 目录。报告包括浏览器版本、HTML 和两个 JSON 的哈希及逐项结果。异常以非零退出。

构建器负责生成纹理和纯数据。播放器将骨骼姿态、指针和本地网格映射到 WebGL 画布，页面提供评审控件。正式宿主的文件校验、协议和输入路由另行验收。
