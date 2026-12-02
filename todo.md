# 待办

- [ ] 确认头显是 VIVE Pro 还是 VIVE Pro 2（2026-12-02 记）。两代的规格已记在 docs/design/target_device.md，那里第 2 节写了怎样分辨。如果是 Pro 2，再定每帧预算按 90 Hz 还是 120 Hz 算；确认后告诉 Agent，写进开发规范 §7.1。

- [ ] 跑通打包流程，并给测试场景加数据录制功能（2026-12-02 记）。按某个键开始录制，让测试者把可能用到的手势多录几遍、每种重复几次；录下的数据拿回开发机，直接用来验证手势识别。实际可用的那台机器用 SteamVR。

- [ ] 用示例数据和参考图把 ReGS 的流程跑通（2026-12-02 记）。代码仓库是 https://github.com/HarukiYqM/Reference-based-Scene-Stylization ，已加为子仓库 external/ReGS；示例数据要从作者给的 Google Drive 下载。
