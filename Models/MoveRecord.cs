using System;

namespace DeskBox.Models;

public class MoveRecord
{
    public Guid BatchId { get; set; }
    public string SourcePath { get; set; } = string.Empty;
    public string DestinationPath { get; set; } = string.Empty;
    public DateTime MovedAt { get; set; }
}
