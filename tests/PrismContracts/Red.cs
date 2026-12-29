using Prism.SourceGenerators;

namespace PrismContracts;

[RegisterTransient<IService>(Name = "red", IfNotRegistered = true)]
public partial class Red { }
