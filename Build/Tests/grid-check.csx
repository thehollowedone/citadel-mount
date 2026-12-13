var mount = await Sandbox.Mounting.Directory.Mount("deadlock");
if (mount?.IsMounted != true) return new {Ready=false};
var pack=typeof(Deadlock.DeadlockMapLighting).GetMethod("PackGrid",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
var lists=new List<BBox?>[]{new(),new()};
lists[0].Add(new BBox(Vector3.Zero,new Vector3(256,0,0)));
lists[1].Add(null);
lists[1].Add(new BBox(new Vector3(330,0,0),new Vector3(512,0,0)));
object[] input={lists,new BBox(Vector3.Zero,new Vector3(512,0,0)),null,null,null,null};
var small=(uint[])pack.Invoke(null,input);
bool exact=small.SequenceEqual(new uint[]{8,1,9,1,10,1,11,2,0,0,0,0,1});
lists[0].Clear();
lists[1].Clear();
for(int i=0;i<32;i++) lists[1].Add(null);
input[1]=new BBox(Vector3.Zero,Vector3.One*14336);
var large=(uint[])pack.Invoke(null,input);
int cells=(int)input[3]*(int)input[4]*(int)input[5];
bool intact=cells>0 && large.Length==cells*36 && (float)input[2]>256 && large.Length<=4194304;
for(int cell=0;cell<cells && intact;cell++)
{
    int first=cells*4+cell*32;
    intact=large[cell*4+1]==0 && large[cell*4+2]==first && large[cell*4+3]==32;
    for(int item=0;item<32 && intact;item++) intact=large[first+item]==item;
}
return new {Ready=true,Passed=exact && intact,exact,intact,cells,bytes=large.Length*4,step=input[2]};
