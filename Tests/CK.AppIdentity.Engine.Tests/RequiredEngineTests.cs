using CK.Setup;
using NUnit.Framework;
using Shouldly;
using System.Linq;
using System.Reflection;

namespace CK.AppIdentity.Engine.Tests;

[TestFixture]
public class RequiredEngineTests
{
    // The engines of a Builder are the [RequiredEngine] closure of the packages of its Apps (the configurator computes
    // them): a model whose types carry an engine attribute declares the engine of its implementation.
    [TestCase( typeof( ApplicationIdentityService ), "CK.AppIdentity.Engine" )]
    [TestCase( typeof( PartyClient ), "CK.AppIdentity.PartyClient.Engine" )]
    public void a_model_declares_the_engine_of_its_engine_attributes( System.Type modelType, string engine )
    {
        modelType.Assembly.GetCustomAttributesData()
                 .Where( d => d.AttributeType == typeof( RequiredEngineAttribute ) )
                 .Select( d => (string?)d.ConstructorArguments[0].Value )
                 .ShouldContain( engine );
    }
}
