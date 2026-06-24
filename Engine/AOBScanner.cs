using MemoryAOB.Interop;
using MemoryAOB.Models;
using MemoryAOB.Services;

namespace MemoryAOB.Engine;

public class AOBScanner
{
    public event EventHandler<ScannerProgressEventArgs>? ProgressChanged;
    public event EventHandler<string>? ErrorOccurred;

    /// <summary>
    /// 异步扫描目标进程中所有AOB特征码
    /// </summary>
    /// <param name="processName">目标进程名称</param>
    /// <param name="patterns">要扫描的AOB特征码列表</param>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>扫描到的AOBTask列表</returns>
    public async Task<List<AOBTask>> ScanAsync(
        string processName,
        IEnumerable<AOBInfo> patterns,
        CancellationToken cancellationToken = default)
    {
        var tasks = new List<AOBTask>();

        if (!MemMannager.Instance.M.OpenProcess(processName))
        {
            ErrorOccurred?.Invoke(this, $"无法打开进程: {processName}");
            return tasks;
        }

        foreach (var aobInfo in patterns)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var results = await MemMannager.Instance.M.AoBScan(aobInfo.AOBCode);

                if (results.Count() == 0)
                {
                    Console.WriteLine($"({aobInfo.Name})地址未找到!");
                    ProgressChanged?.Invoke(this, new ScannerProgressEventArgs
                    {
                        Pattern = aobInfo,
                        FoundAddress = null,
                        Success = false
                    });
                }
                else
                {
                    var injectAddress = (ulong)results.FirstOrDefault();

                    var task = new AOBTask
                    {
                        AobInfo = aobInfo,
                        AOBAdress = injectAddress,
                        InjectCode = aobInfo.InjectCode,
                    };

                    // 自动读取原始字节码用于恢复功能（JMP 5字节 + FixCode）
                    int fixCodeByteCount = string.IsNullOrEmpty(aobInfo.FixCode)
                        ? 0
                        : aobInfo.FixCode.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
                    int reCodeByteCount = 5 + fixCodeByteCount;
                    byte[] reCodeBuffer = new byte[reCodeByteCount];
                    if (Wapi.ReadProcessMemory(
                        MemMannager.Instance.M.mProc.Handle,
                        (nint)injectAddress,
                        reCodeBuffer,
                        (uint)reCodeByteCount,
                        out IntPtr _))
                    {
                        task.ReCode = string.Join(" ", reCodeBuffer.Select(b => b.ToString("X2")));
                    }
                    tasks.Add(task);

                    Console.WriteLine($"({aobInfo.Name})已找到:{injectAddress:X}");
                    ProgressChanged?.Invoke(this, new ScannerProgressEventArgs
                    {
                        Pattern = aobInfo,
                        FoundAddress = injectAddress,
                        Success = true
                    });
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"扫描({aobInfo.Name})时出错: {ex.Message}");
                ErrorOccurred?.Invoke(this, $"扫描({aobInfo.Name})时出错: {ex.Message}");
            }
        }

        return tasks;
    }
}

public class ScannerProgressEventArgs : EventArgs
{
    public AOBInfo Pattern { get; set; } = null!;
    public ulong? FoundAddress { get; set; }
    public bool Success { get; set; }
}
