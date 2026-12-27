using Paramore.Darker.Core.Tests.TestDoubles;

using Paramore.Darker.Specifications;
using System.Threading.Tasks;
using TestState = Paramore.Darker.Core.Tests.TestDoubles.TestState;

namespace Paramore.Darker.Core.Tests.Specifications;

public class SpecificationTests
{
    [Test]
    public async Task When_evaluating_a_specificaion()
    {
        var specification = new Specification<SpecificationTestState>(state => state.State == TestState.Done);
        await Assert.That(specification.IsSatisfiedBy(new SpecificationTestState { State = TestState.Done })).IsTrue();
        await Assert.That(specification.IsSatisfiedBy(new SpecificationTestState { State = TestState.Ready })).IsFalse();
    }

    [Test]
    public async Task When_combining_specifications_with_and()
    {
        var doneSpecification = new Specification<SpecificationTestState>(state => state.State == TestState.Done);
        var runningSpecification = new Specification<SpecificationTestState>(state => state.State == TestState.Running);
        var combinedSpecification = doneSpecification.And(runningSpecification);

        await Assert.That(combinedSpecification.IsSatisfiedBy(new SpecificationTestState { State = TestState.Done })).IsFalse();
        await Assert.That(combinedSpecification.IsSatisfiedBy(new SpecificationTestState { State = TestState.Running })).IsFalse();
    }

    [Test]
    public async Task When_combining_specifications_with_or()
    {
        var doneSpecification = new Specification<SpecificationTestState>(state => state.State == TestState.Done);
        var runningSpecification = new Specification<SpecificationTestState>(state => state.State == TestState.Running);
        var combinedSpecification = doneSpecification.Or(runningSpecification);

        await Assert.That(combinedSpecification.IsSatisfiedBy(new SpecificationTestState { State = TestState.Done })).IsTrue();
        await Assert.That(combinedSpecification.IsSatisfiedBy(new SpecificationTestState { State = TestState.Running })).IsTrue();
        await Assert.That(combinedSpecification.IsSatisfiedBy(new SpecificationTestState { State = TestState.Ready })).IsFalse();
    }

    [Test]
    public async Task When_negating_a_specification()
    {
        var doneSpecification = new Specification<SpecificationTestState>(state => state.State == TestState.Done);
        var notDoneSpecification = doneSpecification.Not();

        await Assert.That(notDoneSpecification.IsSatisfiedBy(new SpecificationTestState { State = TestState.Done })).IsFalse();
        await Assert.That(notDoneSpecification.IsSatisfiedBy(new SpecificationTestState { State = TestState.Ready })).IsTrue();
    }

    [Test]
    public async Task When_combining_specifications_with_and_not()
    {
        var doneSpecification = new Specification<SpecificationTestState>(state => state.State == TestState.Done);
        var runningSpecification = new Specification<SpecificationTestState>(state => state.State == TestState.Running);
        var combinedSpecification = doneSpecification.AndNot(runningSpecification);

        await Assert.That(combinedSpecification.IsSatisfiedBy(new SpecificationTestState { State = TestState.Done })).IsTrue();
        await Assert.That(combinedSpecification.IsSatisfiedBy(new SpecificationTestState { State = TestState.Running })).IsFalse();
    }

    [Test]
    public async Task When_combining_specifications_with_or_not()
    {
        var doneSpecification = new Specification<SpecificationTestState>(state => state.State == TestState.Done);
        var runningSpecification = new Specification<SpecificationTestState>(state => state.State == TestState.Running);
        var combinedSpecification = doneSpecification.OrNot(runningSpecification);

        await Assert.That(combinedSpecification.IsSatisfiedBy(new SpecificationTestState { State = TestState.Done })).IsTrue();
        await Assert.That(combinedSpecification.IsSatisfiedBy(new SpecificationTestState { State = TestState.Ready })).IsTrue();
        await Assert.That(combinedSpecification.IsSatisfiedBy(new SpecificationTestState { State = TestState.Running })).IsFalse();
    }
}
    
    
