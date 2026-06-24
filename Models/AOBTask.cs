namespace MemoryAOB.Models;

public class AOBTask
{
    public AOBInfo AobInfo { get; set; } = null!;
    public ulong AOBAdress { get; set; }
    public string InjectCode { get; set; } = string.Empty;
    public ulong FreeAddress { get; set; }
    public bool isActive { get; set; }
    /// <summary>
    /// 扫描时自动读取的原始字节码，用于恢复功能时优先使用
    /// </summary>
    public string ReCode { get; set; } = string.Empty;
}
