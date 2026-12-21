using System.Text.Json;
using System.Text.Json.Serialization;
using Keldoryx.ShellMenu.Core.Logging;
using Keldoryx.ShellMenu.Core.Operations;
using Keldoryx.ShellMenu.Core.Services;

namespace Keldoryx.ShellMenu.Core;

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, UseStringEnumConverter = true)]
[JsonSerializable(typeof(SelectionPayload))]
[JsonSerializable(typeof(OperationRecord))]
[JsonSerializable(typeof(OperationRequest))]
[JsonSerializable(typeof(OperationResult))]
[JsonSerializable(typeof(AclBackup))]
[JsonSerializable(typeof(DeleteResult))]
[JsonSerializable(typeof(AppSettings))]
public partial class CoreJsonContext : JsonSerializerContext;
