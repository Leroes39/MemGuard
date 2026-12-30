MemGuard JVM Agent（可选，默认不注入）
====================================

用途：让 MemGuard 能读取任意 Java 程序（Minecraft、服务端、其他 Java 游戏/软件）的
JVM 堆、GC 次数/耗时、线程数；并允许你在 MemGuard 里手动请求一次 GC。

怎么启用（用户自行在启动参数中加入，MemGuard 不会自动注入）：
  在 Minecraft 启动器的“JVM 参数”或 Java 命令行中加一行：
    -javaagent:"<内存小憩目录>\tools\jvm\MemGuardJvmAgent.jar"

  可选参数（不写则只监控，不自动 GC）：
    -javaagent:"<目录>\tools\jvm\MemGuardJvmAgent.jar"=autoGc=88
      堆使用率达到 88% 时，由 Agent 最多每 60 秒触发一次 GC（冷却 60 秒）。
      注意：这只是“托管 GC”，只能回收垃圾对象；无法回收仍被引用的对象/线程，
      也不能修复真正的内存泄漏。默认关闭。

手动 GC（推荐方式）：
  tools\MemGuardCli.exe --jvm-gc             （自动挑 Minecraft 的 JVM）
  tools\MemGuardCli.exe --jvm-gc <PID>       （指定 Java 进程）
  也可以不用 Agent：若 Java 同目录/PATH 有 jcmd.exe（装了 JDK），
  MemGuard 会自动用 jcmd 读取堆信息和执行 GC。

Agent 做什么：
  - 每 2 秒读取标准 JMX（MemoryMXBean/ThreadMXBean/GarbageCollectorMXBean）；
  - 写入 %TEMP%\MemGuardJvmAgent-<pid>.stats（纯文本 key=value）；
  - 轮询 %TEMP%\MemGuardJvmAgent-<pid>.gc 请求文件（只有 MemGuard 在你手动
    --jvm-gc 时写入），收到后调用一次 System.gc()；
  - 若你设置了 autoGc=88，则额外按阈值触发 GC（最多每 60 秒一次）。
  - 不修改任何游戏类、不 hook、不注入其他进程、不杀进程、不联网。

重要边界：
  - GC 只能回收垃圾；仍被引用的对象、静态集合、线程、native/元空间等不会被回收。
  - “已提交堆（committed）”高不等于泄漏；ZGC/G1 可能延迟归还已提交页。
  - 线程持续增长、GC 后堆低点仍不断上涨，通常说明是真实泄漏：
    需要修复/更新 Mod 或软件，合理设置 -Xmx（16GB 机器优先 8–10GB），保存后重启。
  - JVM 21 的虚拟线程可能不计入 OS 线程数；Agent 读取的是 JVM ThreadMXBean 的线程数。
