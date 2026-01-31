using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace FasterBackup.Models;

public partial class Setting
{
    [Key]
    [DatabaseGenerated( DatabaseGeneratedOption.Identity )]
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public string Value { get; set; } = "";
}