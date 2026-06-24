namespace MemoryAOB.Models;

public class AOBInfo
{
    public string Name { get; set; } = string.Empty;
    public string type { get; set; } = string.Empty;
    public string AOBCode { get; set; } = string.Empty;
    public int AOBCodeLineByteCount { get; set; }
    public string InjectCode { get; set; } = string.Empty;
    public string FixCode { get; set; } = string.Empty;
    /// <summary>
    /// 用户配置的原始字节码(不含通配符)，作为自动读取失败时的回退值
    /// </summary>
    public string ReCode { get; set; } = string.Empty;
}
