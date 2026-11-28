using EscapeFromWork.Rules;
using NUnit.Framework;

namespace EscapeFromWork.Tests
{
    /// <summary>10×6 网格背包：放置、堆叠、旋转、负重、取放（01 §3 / M3）。</summary>
    public sealed class GridInventoryTests
    {
        private static ItemDef Mug => ItemDb.Get("t0-office-mug");

        private static ItemDef Paper => ItemDb.Get("t0-paper-stack");

        private static ItemDef Laptop => ItemDb.Get("t2-laptop");

        private static ItemDef ServerBlade => ItemDb.Get("t3-server-blade");

        private static string CellId(GridInventory inventory, int x, int y)
        {
            ItemStack? stack = inventory.At(x, y);
            return stack.HasValue ? stack.Value.Def.Id : null;
        }

        [Test]
        public void Grid_IsTenBySix()
        {
            GridInventory inventory = new GridInventory();
            Assert.That(inventory.Width, Is.EqualTo(10));
            Assert.That(inventory.Height, Is.EqualTo(6));
            Assert.That(inventory.MaxWeightKg, Is.EqualTo(25f));
            Assert.That(inventory.OccupiedCells, Is.EqualTo(0));
        }

        [Test]
        public void Place_RejectsOutOfRange()
        {
            GridInventory inventory = new GridInventory();
            Assert.That(inventory.TryPlace(Laptop, 1, 9, 0, false), Is.False, "2 宽放在第 9 列会越界");
            Assert.That(inventory.TryPlace(Mug, 1, 0, 6, false), Is.False, "第 6 行越界");
            Assert.That(inventory.TryPlace(Mug, 1, -1, 0, false), Is.False);
            Assert.That(inventory.OccupiedCells, Is.EqualTo(0));
        }

        [Test]
        public void Place_AcceptsRotation()
        {
            GridInventory inventory = new GridInventory();
            Assert.That(inventory.TryPlace(ServerBlade, 1, 9, 0, false), Is.False);
            Assert.That(inventory.TryPlace(ServerBlade, 1, 7, 0, true), Is.True, "旋转后 3 宽 2 高，第 7 列刚好放下");
            Assert.That(inventory.OccupiedCells, Is.EqualTo(6));
        }

        [Test]
        public void TryAdd_FillsStacksFirst()
        {
            GridInventory inventory = new GridInventory();
            Assert.That(inventory.TryAdd(Paper, 6), Is.True);
            Assert.That(inventory.TryAdd(Paper, 6), Is.True);
            Assert.That(inventory.CountOf(Paper.Id), Is.EqualTo(12));
            Assert.That(inventory.OccupiedCells, Is.EqualTo(2), "10 + 2 两摞，不是 12 格");
        }

        [Test]
        public void TryAdd_ReturnsFalseWhenNoRoom()
        {
            GridInventory inventory = new GridInventory(2, 2, 1000f);
            Assert.That(inventory.TryAdd(Mug, 4), Is.True);
            Assert.That(inventory.OccupiedCells, Is.EqualTo(4));
            Assert.That(inventory.TryAdd(Mug, 1), Is.False);
            Assert.That(inventory.CountOf(Mug.Id), Is.EqualTo(4), "放不下时不该部分放入");
        }

        [Test]
        public void Weight_RefusesOverload()
        {
            GridInventory inventory = new GridInventory(10, 6, 1f);
            Assert.That(inventory.TryAdd(Mug, 3), Is.False);
            Assert.That(inventory.CountOf(Mug.Id), Is.EqualTo(0));
            Assert.That(inventory.TotalWeight, Is.EqualTo(0f));
        }

        [Test]
        public void Remove_SpansMultipleStacks()
        {
            GridInventory inventory = new GridInventory();
            Assert.That(inventory.TryAdd(Paper, 15), Is.True);
            Assert.That(inventory.CountOf(Paper.Id), Is.EqualTo(15));
            Assert.That(inventory.Remove(Paper.Id, 12), Is.EqualTo(12));
            Assert.That(inventory.CountOf(Paper.Id), Is.EqualTo(3));
        }

        [Test]
        public void Move_ToOccupiedFails()
        {
            GridInventory inventory = new GridInventory();
            Assert.That(inventory.TryPlace(Mug, 1, 0, 0, false), Is.True);
            Assert.That(inventory.TryPlace(Mug, 1, 1, 0, false), Is.True);
            Assert.That(inventory.Move(0, 0, 1, 0, false), Is.False);
            Assert.That(CellId(inventory, 0, 0), Is.EqualTo(Mug.Id));
        }

        [Test]
        public void TotalValue_SumsValueTimesCount()
        {
            GridInventory inventory = new GridInventory();
            Assert.That(inventory.TryAdd(Mug, 3), Is.True);
            Assert.That(inventory.TryAdd(Paper, 4), Is.True);
            long expected = 3L * Mug.Value + 4L * Paper.Value;
            Assert.That(inventory.TotalValue, Is.EqualTo(expected));
        }

        [Test]
        public void Determinism_AutoPlaceIsOrderStable()
        {
            GridInventory a = new GridInventory();
            GridInventory b = new GridInventory();
            ItemDef[] order = { Mug, Laptop, Paper, ServerBlade, Mug, Paper };
            int[] counts = { 2, 1, 3, 1, 1, 4 };
            for (int i = 0; i < order.Length; i++)
            {
                Assert.That(a.TryAdd(order[i], counts[i]), Is.True);
                Assert.That(b.TryAdd(order[i], counts[i]), Is.True);
            }

            Assert.That(a.OccupiedCells, Is.EqualTo(b.OccupiedCells));
            for (int y = 0; y < a.Height; y++)
            {
                for (int x = 0; x < a.Width; x++)
                {
                    Assert.That(CellId(b, x, y), Is.EqualTo(CellId(a, x, y)), "格子 (" + x + "," + y + ") 落位不一致");
                }
            }
        }
    }
}
