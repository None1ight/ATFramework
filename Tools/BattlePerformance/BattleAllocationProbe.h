#pragma once

#include <stdint.h>

#if defined(__cplusplus)
extern "C"
{
#endif

#define BATTLE_ALLOCATION_EXPORT __attribute__((visibility("default")))

// 只在显式性能入口调用；成功表示接口可用且已订阅已有和后建 marker。
BATTLE_ALLOCATION_EXPORT int BattleAllocationProbeInitialize(void);

// 成功为 1。仅打开当前线程，拒绝嵌套、未启用 Profiler 或尚未接入 GC.Alloc 的采集。
BATTLE_ALLOCATION_EXPORT int BattleAllocationProbeBegin(void);

// 先关闭当前线程 scope，再写出事件数和错误数；任一错误返回 -1，不能作为零分配通过。
BATTLE_ALLOCATION_EXPORT int64_t BattleAllocationProbeEnd(int64_t* allocations, int64_t* invalidMetadata);

#if defined(__cplusplus)
}
#endif
