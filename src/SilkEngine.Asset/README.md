# 关于namespace
- 这个文件夹的名字是SilkEngine.Asset，但是内部是SilkEngine.Core.AssetSystem, 这是刻意的行为。
- Asset是作为资产门面存在，但是这个文件夹里存放的是具体的行为
- 这里主要负责两个内容：
  > - 1、资产的实际导入行为逻辑（磁盘资源编辑时导入）
  > - 2、资产运行时对象加载的逻辑（IO到运行时对象）