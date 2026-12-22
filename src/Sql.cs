using System;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Text;
sealed partial class Runtime {
    const string sqlLib="winsqlite3.dll";
    [DllImport(sqlLib,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern int sqlite3_open16(string path,out IntPtr db);
    [DllImport(sqlLib)]static extern int sqlite3_close(IntPtr db);
    [DllImport(sqlLib)]static extern int sqlite3_prepare16_v2(IntPtr db,IntPtr sql,int length,out IntPtr stmt,out IntPtr tail);
    [DllImport(sqlLib)]static extern int sqlite3_bind_parameter_count(IntPtr stmt);
    [DllImport(sqlLib)]static extern int sqlite3_bind_double(IntPtr stmt,int index,double val);
    [DllImport(sqlLib)]static extern int sqlite3_bind_int(IntPtr stmt,int index,int val);
    [DllImport(sqlLib,CharSet=CharSet.Unicode,ExactSpelling=true)]static extern int sqlite3_bind_text16(IntPtr stmt,int index,string val,int length,IntPtr copy);
    [DllImport(sqlLib)]static extern int sqlite3_step(IntPtr stmt);
    [DllImport(sqlLib)]static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(sqlLib)]static extern int sqlite3_changes(IntPtr db);
    [DllImport(sqlLib)]static extern int sqlite3_column_count(IntPtr stmt);
    [DllImport(sqlLib)]static extern int sqlite3_column_type(IntPtr stmt,int i);
    [DllImport(sqlLib)]static extern IntPtr sqlite3_column_name16(IntPtr stmt,int i);
    [DllImport(sqlLib)]static extern IntPtr sqlite3_column_text16(IntPtr stmt,int i);
    [DllImport(sqlLib)]static extern int sqlite3_column_bytes16(IntPtr stmt,int i);
    [DllImport(sqlLib)]static extern double sqlite3_column_double(IntPtr stmt,int i);
    [DllImport(sqlLib)]static extern IntPtr sqlite3_errmsg16(IntPtr db);
    [DllImport(sqlLib)]static extern void sqlite3_interrupt(IntPtr db);
    object Sql(string path,string sql,Values args,bool query){
        IntPtr db=IntPtr.Zero,stmt=IntPtr.Zero,tail;
        if(sql.Contains("\0"))throw new Exception("Invalid SQL.");
        try{
            int rc=sqlite3_open16(path,out db);
            Action<int> check=status=>{Poll();if(status!=0)throw new Exception("SQLite: "+(db==IntPtr.Zero?"Cannot open database":Marshal.PtrToStringUni(sqlite3_errmsg16(db))));};
            check(rc);
            using(Cancel.Register(()=>sqlite3_interrupt(db))){
                IntPtr command=Marshal.StringToHGlobalUni(sql);
                try {
                    check(sqlite3_prepare16_v2(db,command,-1,out stmt,out tail));
                    if(stmt==IntPtr.Zero||!String.IsNullOrWhiteSpace(Marshal.PtrToStringUni(tail)))throw new Exception("Use one SQL statement per call.");
                } finally {Marshal.FreeHGlobal(command);}
                if(sqlite3_bind_parameter_count(stmt)!=args.Count)throw new Exception("Supply one value for each SQL placeholder.");
                for(int i=0;i<args.Count;i++){
                    object v=args.Read(i);
                    if(v is double)check(sqlite3_bind_double(stmt,i+1,(double)v));
                    else if(v is bool)check(sqlite3_bind_int(stmt,i+1,(bool)v?1:0));
                    else if(v!=null)check(sqlite3_bind_text16(stmt,i+1,Text(v),Text(v).Length*2,new IntPtr(-1)));
                }
                var rows=new Values();
                while((rc=sqlite3_step(stmt))==100){
                    Poll();
                    if(!query)continue;
                    var row=new Dictionary<string,Slot>();
                    for(int i=0;i<sqlite3_column_count(stmt);i++){
                        int kind=sqlite3_column_type(stmt,i);
                        if(kind==4)throw new Exception("Convert binary columns to hex text in your query.");
                        object v=kind==5?null:kind==3?(object)Marshal.PtrToStringUni(sqlite3_column_text16(stmt,i),sqlite3_column_bytes16(stmt,i)/2):(object)Finite(sqlite3_column_double(stmt,i));
                        row[Marshal.PtrToStringUni(sqlite3_column_name16(stmt,i))]=new Slot(v,false);
                    }
                    rows.Add(row);
                }
                if(rc!=101)check(rc);
                return query?(object)rows:(double)sqlite3_changes(db);
            }
        }finally{
            if(stmt!=IntPtr.Zero)sqlite3_finalize(stmt);
            if(db!=IntPtr.Zero)sqlite3_close(db);
        }
    }
}
