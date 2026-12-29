var v = new Vm();
v.Age = 4;
if (v.HasErrors || v.Age != 4 || v.LoadCommand == null) throw new System.Exception("Invalid initial state");
v.IncreaseCommand.Execute();
if (v.Age != 5) throw new System.Exception("Command did not execute");
System.Console.WriteLine("Age=5 HasErrors=false " + typeof(Vm).BaseType.Assembly.Location);
