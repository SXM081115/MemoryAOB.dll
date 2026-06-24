using Memory;
using MemoryAOB.Interop;
using MemoryAOB.Models;
using MemoryAOB.Services;
using MemoryAOB.Utilities;

namespace MemoryAOB.Engine;

public class AOBInjector
{
    public event EventHandler<string>? StatusChanged;
    public event EventHandler<string>? ErrorOccurred;

    /// <summary>
    /// 应用AOB注入
    /// </summary>
    public bool ApplyTask(AOBTask aobTask)
    {
        if (aobTask.isActive)
        {
            StatusChanged?.Invoke(this, $"{aobTask.AobInfo.Name}功能已经激活!");
            return false;
        }

        // 暂停线程
        Wapi.SuspendThread(MemMannager.Instance.M.mProc.Handle);

        var fminfo = MemoryUtils.FindFreeBlockForRegion(
            MemMannager.Instance.M.mProc.Handle,
            (nint)aobTask.AOBAdress, 24);

        if (fminfo == IntPtr.Zero)
        {
            Wapi.ResumeThread(MemMannager.Instance.M.mProc.Handle);
            ErrorOccurred?.Invoke(this, $"功能({aobTask.AobInfo.Name})未找到空闲内存区域.");
            return false;
        }

        aobTask.FreeAddress = (ulong)fminfo;

        // 开辟内存
        var result = Wapi.VirtualAllocEx(
            MemMannager.Instance.M.mProc.Handle, fminfo, 24,
            MemHelper.AllocationType.Reserve | MemHelper.AllocationType.Commit,
            Imps.MemoryProtection.ExecuteReadWrite);

        // 预处理注入
        string code1 = MemHelper.CalculateJmpRel32((ulong)aobTask.AOBAdress, (ulong)fminfo);
        string code2;
        if (aobTask.AobInfo.AOBCodeLineByteCount != 0)
        {
            code2 = MemHelper.CalculateJmpRel32(
                (ulong)fminfo + (ulong)aobTask.InjectCode.Split(" ").Count(),
                aobTask.AOBAdress + (ulong)aobTask.AobInfo.AOBCodeLineByteCount);
        }
        else
        {
            code2 = MemHelper.CalculateJmpRel32(
                (ulong)fminfo + (ulong)aobTask.InjectCode.Split(" ").Count(),
                aobTask.AOBAdress + (ulong)aobTask.AobInfo.AOBCode.Split(" ").Count());
        }

        // AOB处注入
        MemMannager.Instance.M.WriteMemory($"{aobTask.AOBAdress:X}", "bytes",
            $"{code1} {aobTask.AobInfo.FixCode}");

        // 注入核心代码
        string rcode = aobTask.InjectCode;
        string[] codeBlock = rcode.Split(" ");
        int length = codeBlock.Count();
        byte[] lpBuffer = new byte[length];
        if (rcode != "")
        {
            for (int index = 0; index < length; ++index)
                lpBuffer[index] = Convert.ToByte(codeBlock[index], 16);
        }

        // 更改保护
        Imps.MemoryProtection oldProtect;
        bool vperesult = Wapi.VirtualProtectEx(
            MemMannager.Instance.M.mProc.Handle, fminfo,
            (uint)lpBuffer.Length,
            Imps.MemoryProtection.ExecuteReadWrite,
            out oldProtect);

        if (!vperesult)
        {
            Wapi.ResumeThread(MemMannager.Instance.M.mProc.Handle);
            ErrorOccurred?.Invoke(this, $"功能({aobTask.AobInfo.Name})更改代码保护失败.");
            return false;
        }

        // 注入核心代码
        bool success;
        if (rcode == "")
        {
            success = MemMannager.Instance.M.WriteMemory($"{fminfo:X}", "bytes", $"{code2}", "", null, false);
        }
        else
        {
            success = MemMannager.Instance.M.WriteMemory($"{fminfo:X}", "bytes", $"{rcode} {code2}", "", null, false);
        }

        if (!success)
        {
            Wapi.ResumeThread(MemMannager.Instance.M.mProc.Handle);
            ErrorOccurred?.Invoke(this, $"功能({aobTask.AobInfo.Name})写入内存失败.");
            return false;
        }

        // 恢复原始保护
        Wapi.VirtualProtectEx(MemMannager.Instance.M.mProc.Handle, fminfo,
            (uint)lpBuffer.Length, oldProtect, out _);
        Wapi.ResumeThread(MemMannager.Instance.M.mProc.Handle);

        aobTask.isActive = true;
        return true;
    }

    /// <summary>
    /// 恢复单个AOB任务
    /// </summary>
    public bool RecoverTask(AOBTask aobTask)
    {
        var processHandle = MemMannager.Instance.M.mProc.Handle;

        if (!aobTask.isActive)
        {
            StatusChanged?.Invoke(this, $"{aobTask.AobInfo.Name}功能未激活,无需复原!");
            return false;
        }

        Wapi.SuspendThread(processHandle);
        ReleaseAddress(aobTask);

        // 优先使用扫描时自动读取的原始字节码
        bool success = false;
        if (!string.IsNullOrEmpty(aobTask.ReCode))
        {
            success = MemMannager.Instance.M.WriteMemory(
                aobTask.AOBAdress.ToString("X"), "bytes",
                aobTask.ReCode);
        }

        // 自动读取为空或写入失败时，回退到用户配置的ReCode作为最后保底
        if (!success && !string.IsNullOrEmpty(aobTask.AobInfo.ReCode))
        {
            success = MemMannager.Instance.M.WriteMemory(
                aobTask.AOBAdress.ToString("X"), "bytes",
                aobTask.AobInfo.ReCode);
        }

        if (success)
        {
            StatusChanged?.Invoke(this, $"复原功能({aobTask.AobInfo.Name})成功:{aobTask.AOBAdress:X}");
            aobTask.isActive = false;
        }
        else
        {
            ErrorOccurred?.Invoke(this, $"复原功能({aobTask.AobInfo.Name})失败:{aobTask.AOBAdress:X}");
        }

        Wapi.ResumeThread(processHandle);
        return success;
    }

    /// <summary>
    /// 恢复所有AOB任务
    /// </summary>
    public void RecoverAll(IEnumerable<AOBTask> tasks)
    {
        var processHandle = MemMannager.Instance.M.mProc.Handle;
        Wapi.SuspendThread(processHandle);

        foreach (var aobTask in tasks)
        {
            // 优先使用扫描时自动读取的原始字节码
            bool success = false;
            if (!string.IsNullOrEmpty(aobTask.ReCode))
            {
                success = MemMannager.Instance.M.WriteMemory(
                    aobTask.AOBAdress.ToString("X"), "bytes",
                    aobTask.ReCode);
            }

            // 自动读取为空或写入失败时，回退到用户配置的ReCode作为最后保底
            if (!success && !string.IsNullOrEmpty(aobTask.AobInfo.ReCode))
            {
                success = MemMannager.Instance.M.WriteMemory(
                    aobTask.AOBAdress.ToString("X"), "bytes",
                    aobTask.AobInfo.ReCode);
            }

            if (!aobTask.isActive)
            {
                continue;
            }

            ReleaseAddress(aobTask);
            aobTask.isActive = false;
        }

        Wapi.ResumeThread(processHandle);
    }

    /// <summary>
    /// 释放单个任务分配的内存
    /// </summary>
    public void ReleaseAddress(AOBTask aobTask)
    {
        if ((nint)aobTask.FreeAddress != IntPtr.Zero)
        {
            Wapi.VirtualFreeEx(
                MemMannager.Instance.M.mProc.Handle,
                (nint)aobTask.FreeAddress,
                0, MemHelper.FreeType.Release);
        }
    }

    /// <summary>
    /// 释放所有任务分配的内存
    /// </summary>
    public void ReleaseAll(IEnumerable<AOBTask> tasks)
    {
        foreach (var aobTask in tasks)
        {
            if ((nint)aobTask.FreeAddress != IntPtr.Zero)
            {
                bool freed = Wapi.VirtualFreeEx(
                    MemMannager.Instance.M.mProc.Handle,
                    (nint)aobTask.FreeAddress,
                    0, MemHelper.FreeType.Release);

                if (freed)
                {
                    StatusChanged?.Invoke(this, $"释放内存成功({aobTask.AobInfo.Name}):{(nint)aobTask.FreeAddress:X}");
                }
                else
                {
                    ErrorOccurred?.Invoke(this, $"释放内存失败({aobTask.AobInfo.Name})");
                }
            }
        }
    }
}
