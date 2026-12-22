using System;
using System.Data;
using Benday.CommandsFramework.DataFormatting;
using Benday.SqlUtils.ShovelCli;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Benday.SqlUtils.UnitTests
{
    [TestClass]
    public class CommandTableOutputFixture
    {
        private static DataTable CreateDataTable()
        {
            var table = new DataTable();

            table.Columns.Add("table_name", typeof(string));
            table.Columns.Add("Parameter Name", typeof(string));
            table.Columns.Add("row_count", typeof(int));
            table.Columns.Add("create_date", typeof(DateTime));

            table.Rows.Add("Orders", "@id", 1200, new DateTime(2026, 1, 2));
            table.Rows.Add("Customers", DBNull.Value, 35, DBNull.Value);

            return table;
        }

        [TestMethod]
        public void ToCommandTable_KeyIsTheSqlColumnNameWithoutWhitespace()
        {
            var actual = DatabaseCommandBase.ToCommandTable(CreateDataTable(), "Tables");

            Assert.AreEqual("Tables", actual.Name);
            Assert.AreEqual("table_name", actual.Columns[0].Key);
            Assert.AreEqual("ParameterName", actual.Columns[1].Key);
            Assert.AreEqual("Parameter Name", actual.Columns[1].Name);
            Assert.IsTrue(actual.TryGetColumn("TABLE_NAME", out _), "Keys match without regard to case.");
        }

        [TestMethod]
        public void ToCommandTable_KeysThatCollideAreMadeUnique()
        {
            var table = new DataTable();

            table.Columns.Add("a b", typeof(string));
            table.Columns.Add("ab", typeof(string));
            table.Rows.Add("1", "2");

            var actual = DatabaseCommandBase.ToCommandTable(table, "Results");

            Assert.AreEqual("ab", actual.Columns[0].Key);
            Assert.AreEqual("ab_2", actual.Columns[1].Key);
        }

        [TestMethod]
        public void ToCommandTable_ValuesStayTypedAndDbNullBecomesNull()
        {
            var actual = DatabaseCommandBase.ToCommandTable(CreateDataTable(), "Tables");

            Assert.HasCount(2, actual.Rows);
            Assert.AreEqual(1200, actual.Rows[0].GetValue("row_count"));
            Assert.AreEqual(new DateTime(2026, 1, 2), actual.Rows[0].GetValue("create_date"));
            Assert.IsNull(actual.Rows[1].GetValue("create_date"));
            Assert.IsNull(actual.Rows[1].GetValue("ParameterName"));
            Assert.AreEqual(string.Empty, actual.Rows[1].GetText("ParameterName"));
        }

        [TestMethod]
        public void ConsoleFormat_TwoSpacesBetweenColumnsAndADashedLineUnderTheHeadings()
        {
            var table = new CommandTable("Tables");

            table.AddColumn("table_schema");
            table.AddColumn("table_name");
            table.AddColumn("id").Hidden();

            table.AddRow("dbo", "CustomerOrderHistory", 1);
            table.AddRow("sales", "Orders", 2);

            var expected =
                "table_schema  table_name          " + Environment.NewLine +
                "------------  --------------------" + Environment.NewLine +
                "dbo           CustomerOrderHistory" + Environment.NewLine +
                "sales         Orders              " + Environment.NewLine;

            Assert.AreEqual(expected, SqlUtilConsoleOutputProvider.FormatTable(table));
        }
    }
}
