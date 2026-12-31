from pathlib import Path
tree=Path('RobustToolbox/Robust.Shared/Physics/B2DynamicTree.cs')
src=tree.read_text()
def edit(text,replacement):
    global src
    assert src.count(text)==1,(text,src.count(text))
    src=src.replace(text,replacement)
mark='        public int ProxyCount;'
edit(mark,mark+'''

        public long RemoveTotal, RemoveSaving, RemoveMismatch, InsertTotal, InsertSaving, InsertMismatch;
        public string PirateStats(string name)
        {
            var summary=$"{name}={ProxyCount}/{Height}/{RemoveTotal}/{RemoveSaving}/{RemoveMismatch}/{InsertTotal}/{InsertSaving}/{InsertMismatch}";
            RemoveTotal=RemoveSaving=RemoveMismatch=InsertTotal=InsertSaving=InsertMismatch=0;
            return summary;
        }
        public IEnumerable<(T entity,Box2 bounds,int depth)> PirateLeaves()
        {
            for (var i=0;i<_nodes.Length;i++)
            {
                if (!_nodes[i].IsLeaf) continue;
                int depth=0;
                for(var j=_nodes[i].Parent;j!=Proxy.Free;j=_nodes[j].Parent)
                    if (++depth>_nodes.Length) throw new Exception("Tree cycle");
                yield return (_nodes[i].UserData,_nodes[i].Aabb,depth);
            }
        }

        private static bool PirateEqual(in Node x, in Node y)
        {
            return x.Height==y.Height && x.CategoryBits==y.CategoryBits && x.Enlarged==y.Enlarged &&
                Vector128.EqualsAll(x.Aabb.AsVector4.AsVector128().AsInt32(),y.Aabb.AsVector4.AsVector128().AsInt32());
        }''')
mark='                var index = grandParent;\n                while (index != Proxy.Free)'
edit(mark,'                bool skipping=false;\n'+mark)
mark='                    node.Aabb = child1.Aabb.Union(child2.Aabb);\n                    node.CategoryBits = child1.CategoryBits | child2.CategoryBits;\n                    node.Height = (short)(1 + Math.Max(child1.Height, child2.Height));\n\n                    index = node.Parent;'
edit(mark,'                    var before = node;\n'+mark.replace('                    index = node.Parent;', '''                    RemoveTotal++;
                    if (skipping)
                    {
                        RemoveSaving++;
                        if (!PirateEqual(in node, in before)) RemoveMismatch++;
                    }
                    if (PirateEqual(in node,in before)) skipping=true;
                    index = node.Parent;'''))
mark='// Stage 3: walk back up the tree fixing heights and AABBs'
edit(mark,mark+'\n            bool skipping=false;')
mark='                indexNode.Aabb = childNode1.Aabb.Union(childNode2.Aabb);'
edit(mark,'                var before = indexNode;\n'+mark)
mark='                indexNode.Enlarged = childNode1.Enlarged || childNode2.Enlarged;'
edit(mark,mark+'''
                if (!shouldRotate)
                {
                    InsertTotal++;
                    if (skipping)
                    {
                        InsertSaving++;
                        if (!PirateEqual(in indexNode, in before)) InsertMismatch++;
                    }
                    if (index!=newParent && PirateEqual(in indexNode,in before)) skipping=true;
                }''')
tree.write_text(src)
