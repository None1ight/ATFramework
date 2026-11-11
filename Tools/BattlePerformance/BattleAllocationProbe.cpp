#include "BattleAllocationProbe.h"

#include <atomic>
#include <cstddef>
#include <cstring>
#include <limits>

#include <IUnityInterface.h>
#include <IUnityProfiler.h>
#include <IUnityProfilerCallbacks.h>

namespace
{
    enum class RegistrationState
    {
        NotStarted,
        Registering,
        Ready,
        Failed
    };

    struct AllocationScope
    {
        bool Active = false;
        int64_t Bytes = 0;
        int64_t Allocations = 0;
        int64_t InvalidMetadata = 0;
    };

    std::atomic<IUnityProfiler*> Profiler = nullptr;
    std::atomic<IUnityProfilerCallbacks*> Callbacks = nullptr;
    std::atomic<RegistrationState> Registration = RegistrationState::NotStarted;
    std::atomic<bool> MarkerRegistered = false;
    std::atomic<bool> MarkerRegistrationFailed = false;

    // 回调在产生分配的线程执行。热路径不加锁、不分配容器，也不跨回托管。
    thread_local AllocationScope CurrentScope;

    void RecordInvalidMetadata()
    {
        if (CurrentScope.InvalidMetadata < std::numeric_limits<int64_t>::max())
        {
            ++CurrentScope.InvalidMetadata;
        }
    }

    void UNITY_INTERFACE_API OnAllocation(
        const UnityProfilerMarkerDesc*,
        UnityProfilerMarkerEventType eventType,
        uint16_t eventDataCount,
        const UnityProfilerMarkerData* eventData,
        void*)
    {
        if (!CurrentScope.Active)
        {
            return;
        }

        // scoped marker 的 End 没有分配大小；只在 Begin 或 Single 消费一次 metadata。
        if (eventType == kUnityProfilerMarkerEventTypeEnd)
        {
            if (eventDataCount != 0)
            {
                RecordInvalidMetadata();
            }

            return;
        }

        if (eventType != kUnityProfilerMarkerEventTypeBegin && eventType != kUnityProfilerMarkerEventTypeSingle)
        {
            RecordInvalidMetadata();
            return;
        }

        if (CurrentScope.Allocations == std::numeric_limits<int64_t>::max())
        {
            RecordInvalidMetadata();
            return;
        }

        // 事件数包含 metadata 损坏的分配事件；错误数独立报告，禁止把遗漏当成零字节。
        ++CurrentScope.Allocations;

        if (eventDataCount != 1 || eventData == nullptr)
        {
            RecordInvalidMetadata();
            return;
        }

        const UnityProfilerMarkerData& allocation = eventData[0];

        if (allocation.type != kUnityProfilerMarkerDataTypeInt64 ||
            allocation.size != sizeof(int64_t) || allocation.ptr == nullptr)
        {
            RecordInvalidMetadata();
            return;
        }

        int64_t allocationBytes = 0;
        std::memcpy(&allocationBytes, allocation.ptr, sizeof(allocationBytes));

        if (allocationBytes < 0 || allocationBytes > std::numeric_limits<int64_t>::max() - CurrentScope.Bytes)
        {
            RecordInvalidMetadata();
            return;
        }

        CurrentScope.Bytes += allocationBytes;
    }

    void UNITY_INTERFACE_API OnCreateMarker(const UnityProfilerMarkerDesc* marker, void*)
    {
        if (marker == nullptr || marker->name == nullptr || std::strcmp(marker->name, "GC.Alloc") != 0)
        {
            return;
        }

        IUnityProfilerCallbacks* callbacks = Callbacks.load(std::memory_order_acquire);

        if (callbacks == nullptr || callbacks->RegisterMarkerEventCallback(marker, OnAllocation, nullptr) != 0)
        {
            MarkerRegistrationFailed.store(true, std::memory_order_release);
            return;
        }

        MarkerRegistered.store(true, std::memory_order_release);
    }

    bool IsReady()
    {
        return Registration.load(std::memory_order_acquire) == RegistrationState::Ready &&
            !MarkerRegistrationFailed.load(std::memory_order_acquire);
    }
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginLoad(IUnityInterfaces* interfaces)
{
    // 普通游玩只缓存接口，不订阅 marker、不打开 scope，也不改 Profiler 全局状态。
    if (interfaces != nullptr)
    {
        Profiler.store(interfaces->Get<IUnityProfiler>(), std::memory_order_release);
        Callbacks.store(interfaces->Get<IUnityProfilerCallbacks>(), std::memory_order_release);
    }
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginUnload()
{
    RegistrationState previous = Registration.exchange(RegistrationState::NotStarted, std::memory_order_acq_rel);
    IUnityProfilerCallbacks* callbacks = Callbacks.load(std::memory_order_acquire);

    if (callbacks != nullptr && previous != RegistrationState::NotStarted)
    {
        callbacks->UnregisterCreateMarkerCallback(OnCreateMarker, nullptr);
        callbacks->UnregisterMarkerEventCallback(nullptr, OnAllocation, nullptr);
    }

    MarkerRegistered.store(false, std::memory_order_release);
    MarkerRegistrationFailed.store(false, std::memory_order_release);
    Callbacks.store(nullptr, std::memory_order_release);
    Profiler.store(nullptr, std::memory_order_release);
    CurrentScope = AllocationScope{};
}

int BattleAllocationProbeInitialize(void)
{
    IUnityProfiler* profiler = Profiler.load(std::memory_order_acquire);
    IUnityProfilerCallbacks* callbacks = Callbacks.load(std::memory_order_acquire);

    if (profiler == nullptr || callbacks == nullptr || profiler->IsAvailable() == 0)
    {
        return 0;
    }

    if (IsReady())
    {
        return 1;
    }

    RegistrationState expected = RegistrationState::NotStarted;

    if (!Registration.compare_exchange_strong(expected, RegistrationState::Registering, std::memory_order_acq_rel))
    {
        return 0;
    }

    // SDK 保证注册时回放所有已有 marker；随后继续通知动态创建的 marker。
    int result = callbacks->RegisterCreateMarkerCallback(OnCreateMarker, nullptr);

    if (result != 0 || MarkerRegistrationFailed.load(std::memory_order_acquire))
    {
        Registration.store(RegistrationState::Failed, std::memory_order_release);
        callbacks->UnregisterCreateMarkerCallback(OnCreateMarker, nullptr);
        callbacks->UnregisterMarkerEventCallback(nullptr, OnAllocation, nullptr);
        return 0;
    }

    Registration.store(RegistrationState::Ready, std::memory_order_release);
    return 1;
}

int BattleAllocationProbeBegin(void)
{
    if (CurrentScope.Active)
    {
        RecordInvalidMetadata();
        return 0;
    }

    IUnityProfiler* profiler = Profiler.load(std::memory_order_acquire);

    if (!IsReady() || !MarkerRegistered.load(std::memory_order_acquire) ||
        profiler == nullptr || profiler->IsEnabled() == 0)
    {
        return 0;
    }

    CurrentScope = AllocationScope{};
    CurrentScope.Active = true;
    return 1;
}

int64_t BattleAllocationProbeEnd(int64_t* allocations, int64_t* invalidMetadata)
{
    bool wasActive = CurrentScope.Active;
    CurrentScope.Active = false;

    if (!wasActive)
    {
        CurrentScope = AllocationScope{};
        RecordInvalidMetadata();
    }

    IUnityProfiler* profiler = Profiler.load(std::memory_order_acquire);

    if (wasActive && (!IsReady() || profiler == nullptr || profiler->IsEnabled() == 0))
    {
        RecordInvalidMetadata();
    }

    if (allocations == nullptr || invalidMetadata == nullptr)
    {
        RecordInvalidMetadata();
    }

    if (allocations != nullptr)
    {
        *allocations = CurrentScope.Allocations;
    }

    if (invalidMetadata != nullptr)
    {
        *invalidMetadata = CurrentScope.InvalidMetadata;
    }

    return CurrentScope.InvalidMetadata == 0 ? CurrentScope.Bytes : -1;
}
