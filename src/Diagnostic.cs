using System;
using System.Text.RegularExpressions;

sealed class Diagnostic {
    public readonly Project.Origin Origin;
    public readonly int Line,Start,Length;
    public readonly string Location,Message,Code,Marker,Hint,Caller;
    public Diagnostic(Exception error,int line,string file,string source) {
        Origin=Project.Locate(source,line);
        if(Origin!=null){
            source=Origin.Text;line=Origin.Line(line);
            if(!Origin.Root)file=System.IO.Path.GetFileName(Origin.File);
        }
        string[] lines=source.Split('\n');
        Line=Math.Max(1,Math.Min(line,lines.Length));
        string original=lines[Line-1];
        int offset=0;
        for(int i=0;i<Line-1;i++) offset+=lines[i].Length+1;
        int indent=original.Length-original.TrimStart().Length;
        Code=original.TrimStart().Replace("\t","    ");
        Location=file+"   ·   Line "+Line;
        if(error.Data.Contains("function")) {
            Caller="In "+error.Data["function"]+"(), called on line "+error.Data["caller"];
        }
        Message=error.Message;
        Hint=error.Data["hint"] as string;
        if(!error.Data.Contains("raised") && Hint==null) {
            var index=Regex.Match(Message,@"^Index (.+) is outside this list of length (\d+)\.");
            if(index.Success) {
                int count=int.Parse(index.Groups[2].Value);
                Message="There is no item at index "+index.Groups[1].Value+".";
                Hint=count==0 ? "The list is empty. Add an item first." :
                    count==1 ? "This list has one item. Use index 0." : "This list has "+count+" items. Use an index from 0 to "+(count-1)+".";
            } else if(Message=="Cannot change a ct value.") {
                Message="You tried to change a constant.";
                Hint="Remove ct where you first set the value if it should be allowed to change.";
            } else if(Message.StartsWith("Too many nested calls")) {
                Message="The function calls go too deep.";
                Hint="If a function calls itself, add a condition that returns a value before the next call.";
            } else if(Message=="Cannot divide by zero.") {
                Message="Division by zero.";
                Hint="Check the divisor before dividing or taking a remainder. It must be different from 0.";
            } else if(Message=="Expected a number, got null.") {
                Hint="Does your function return a value? Use return 5 to send a number back. print only displays it.";
            } else if(Message=="Expected a number, got text." || Message=="Enter a number.") {
                Hint="Use input age \"Age? \" to detect numbers, or convert existing text with number(age).";
            } else if(Message=="Expected a name here.") {
                Hint="Start a name with a letter or underscore, for example:\nset total 0";
            } else if(Message.StartsWith("Unknown library")) {
                Hint="Open Libraries to find the exact name.";
            } else if(Message.StartsWith("Expected '")) {
                Hint="Check the punctuation around this part of the code.";
            } else if(error is FormatException) {
                Message="This value has the wrong format.";
                Hint="Check the input against the function's expected format in Libraries.";
            } else if(error is OverflowException) {
                Message="The value is too large or too small for this operation.";
            } else if(error is ArgumentOutOfRangeException) {
                Message="An argument is outside the allowed range.";
                Hint="Check the values passed to this function.";
            }
        }
        if(!error.Data.Contains("raised")) {
            if(Message.StartsWith("Unknown variable")) Message+=" This name has no value here.";
            if(Message.StartsWith("Unknown function")) Message+=" Check the spelling and the library name.";
            if(Message=="Missing value.") Message="This instruction ends before its value. For example, set score needs a value like 0.";
            if(Message=="Expected a finite number.") Hint="Check for a negative square root or a calculation too large to store.";
            if(Message=="Expected a whole number in range.") Hint="Use a whole number like 3. Loop bounds and list positions cannot contain fractions.";
            if(Message=="Expected a list.") Hint="Create a list first with set items [1, 2, 3].";
            if(Message=="Expected a number, got text.") Message="This calculation needs a number. Text inside quotes stays text.";
            if(Message=="Expected a number, got null.") Message="This calculation received no value.";
            if(Message=="Expected a name here.") Message="A variable or function name is missing or invalid.";
            if(Message=="Expected \"{\"." || Message=="Expected '{'.") Hint="Open the block with { and close it with }. Example: if score > 0 { print score }";
            if(Message.StartsWith("Unknown library")) Hint="Open Libraries to insert the correct name. Example: + math";
            if(error is System.IO.FileNotFoundException || error is System.IO.DirectoryNotFoundException) Hint="Check the path. Use print filesFolder() to see where Kaze looks for relative paths.";
            if(error is UnauthorizedAccessException) Hint="Choose a folder you can write to and include the filename.";
        }
        Start=offset+indent;
        Length=original.Length-indent;
        if(error.Data.Contains("offset")) {
            int column=(int)error.Data["offset"]-offset+(Origin==null?0:Origin.Delta);
            if(column>=indent && column<=original.Length) {
                Start=offset+column;
                Length=Math.Min(original.Length-column,(int)error.Data["length"]);
                int spaces=original.Substring(indent,column-indent).Replace("\t","    ").Length;
                Marker=new string(' ',spaces)+new string('^',Math.Max(1,Math.Min(Length,80)));
            }
        }
    }
}
