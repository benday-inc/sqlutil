using System;
using Benday.CommandsFramework;
using Benday.SqlUtils.ShovelCli.Commands;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Benday.SqlUtils.UnitTests
{
    [TestClass]
    public class CommandRegistryFixture
    {
        /// <summary>
        /// Mirrors what Program.cs configures, so the registry under test is the one
        /// the tool builds at run time.
        /// </summary>
        private static DefaultProgramOptions GetProgramOptions()
        {
            return new DefaultProgramOptions
            {
                ApplicationName = "sqlutil",
                UsesConfiguration = true
            };
        }

        [TestMethod]
        public void CommandsHaveNoRegistryProblems()
        {
            var registry = CommandRegistry.Build(
                GetProgramOptions(), typeof(ListDatabasesCommand).Assembly);

            foreach (var problem in registry.Problems)
            {
                Console.WriteLine(problem);
            }

            Assert.IsEmpty(registry.Problems);
        }

        [TestMethod]
        public void CommandsHaveNoArgumentProblems()
        {
            var utility = new CommandAttributeUtility(GetProgramOptions());

            var problems = utility.GetArgumentProblems(typeof(ListDatabasesCommand).Assembly);

            foreach (var problem in problems)
            {
                Console.WriteLine(problem);
            }

            Assert.IsEmpty(problems);
        }
    }
}
