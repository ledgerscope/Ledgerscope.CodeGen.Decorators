using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Ledgerscope.CodeGen.Decorators
{
    internal static class OutputGenerator
    {
        public static NamespaceDeclarationSyntax GenerateOutputs(INamedTypeSymbol type)
        {
            var interfaceName = type.Name;
            var className = type.Name.Substring(1);
            var decoratorName = className + "Decorator";

            var constructorParamName = char.ToLower(interfaceName[1]) + interfaceName.Substring(2);
            var fieldName = "_" + constructorParamName;

            var parsedType = type.ToTypeSyntax();

            var ancestorInterfaces = type.AllInterfaces;
            var ancestorMembers = ancestorInterfaces.SelectMany(a => a.GetMembers());
            var members = type.GetMembers().Concat(ancestorMembers).ToArray();

            var modifier = SyntaxFacts.GetText(type.DeclaredAccessibility);
            var accessibilityModifier = SyntaxFactory.Token(SyntaxFacts.GetKeywordKind(modifier));

            var classDeclaration = SyntaxFactory.ClassDeclaration(decoratorName)
                    .AddModifiers(accessibilityModifier, SyntaxFactory.Token(SyntaxKind.AbstractKeyword), SyntaxFactory.Token(SyntaxKind.PartialKeyword))
                    .AddBaseListTypes(SyntaxFactory.SimpleBaseType(parsedType))
                    .AddMembers(getField(parsedType, fieldName))
                    .AddMembers(getConstructor(decoratorName, constructorParamName, parsedType, fieldName, GetCref(type)))
                    .AddMembers(getMembers(type, fieldName).ToArray());

            if (type.TypeParameters.Any())
            {
                classDeclaration = classDeclaration.AddTypeParameterListParameters(type.TypeParameters.Select(tp => SyntaxFactory.TypeParameter(tp.Name)).ToArray());

                foreach (var tp in type.TypeParameters)
                {
                    var clause = tp.GetTypeParameterConstraintClauses();
                    if (clause.Length != 0)
                    {
                        classDeclaration = classDeclaration.AddConstraintClauses(clause);
                    }
                }
            }

            classDeclaration = classDeclaration.WithLeadingTrivia(ClassDocTrivia(type));

            return SyntaxFactory.NamespaceDeclaration(SyntaxFactory.ParseName(type.ContainingNamespace.ToDisplayString()))
                .AddMembers(classDeclaration);
        }

        private static FieldDeclarationSyntax getField(TypeSyntax typeSyntax, string fieldName)
        {
            return SyntaxFactory.FieldDeclaration(SyntaxFactory.VariableDeclaration(typeSyntax)
                    .AddVariables(SyntaxFactory.VariableDeclarator(fieldName))).AddModifiers(SyntaxFactory.Token(SyntaxKind.PrivateKeyword), SyntaxFactory.Token(SyntaxKind.ReadOnlyKeyword));
        }

        private static ConstructorDeclarationSyntax getConstructor(string decoratorName, string constructorParamName, TypeSyntax typeSyntax, string fieldName, string interfaceCref)
        {
            return SyntaxFactory.ConstructorDeclaration(decoratorName)
                    .AddModifiers(SyntaxFactory.Token(SyntaxKind.PublicKeyword))
                    .AddParameterListParameters(SyntaxFactory.Parameter(SyntaxFactory.Identifier(constructorParamName)).WithType(typeSyntax))
                    .WithBody(
                        SyntaxFactory.Block(
                            SyntaxFactory.ExpressionStatement(
                                SyntaxFactory.AssignmentExpression(
                                    SyntaxKind.SimpleAssignmentExpression, SyntaxFactory.IdentifierName(fieldName), SyntaxFactory.IdentifierName(constructorParamName)))))
                    .WithLeadingTrivia(SyntaxFactory.ParseLeadingTrivia(
                        "/// <summary>\n" +
                        $"/// Initializes a new instance of the decorator, wrapping the given <see cref=\"{interfaceCref}\"/>.\n" +
                        "/// </summary>\n" +
                        $"/// <param name=\"{constructorParamName}\">The inner instance that all calls are forwarded to.</param>\n"));
        }

        private static SyntaxTriviaList InheritDocTrivia() => SyntaxFactory.ParseLeadingTrivia("/// <inheritdoc />\n");

        private static SyntaxTriviaList ClassDocTrivia(INamedTypeSymbol type)
        {
            var cref = GetCref(type);
            var text = new StringBuilder()
                .Append("/// <summary>\n")
                .Append($"/// Base decorator for <see cref=\"{cref}\"/> that forwards every member to an inner instance.\n")
                .Append("/// Override members to add behaviour.\n")
                .Append("/// </summary>\n");

            foreach (var tp in type.TypeParameters)
            {
                text.Append($"/// <typeparam name=\"{tp.Name}\">Corresponds to the <c>{tp.Name}</c> type parameter of <see cref=\"{cref}\"/>.</typeparam>\n");
            }

            return SyntaxFactory.ParseLeadingTrivia(text.ToString());
        }

        private static string GetCref(INamedTypeSymbol type) => type.ToDisplayString().Replace('<', '{').Replace('>', '}');

        private static IEnumerable<MemberDeclarationSyntax> getMembers(INamedTypeSymbol type, string fieldName)
        {
            var members = type.GetAllInterfaceMembers();

            foreach (var member in members)
            {
                if (member is IMethodSymbol { MethodKind: MethodKind.Ordinary } method)
                {

                    SimpleNameSyntax identifierName;
                    if (method.TypeParameters.Any())
                    {
                        identifierName = SyntaxFactory.GenericName(SyntaxFactory.Identifier(method.Name))
                            .AddTypeArgumentListArguments(method.TypeParameters.Select(tp => SyntaxFactory.IdentifierName(tp.Name)).ToArray());
                    }
                    else
                    {
                        identifierName = SyntaxFactory.IdentifierName(method.Name);
                    }

                    var methodCall = SyntaxFactory.InvocationExpression(
                        SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, SyntaxFactory.IdentifierName(fieldName), identifierName))
                        .AddArgumentListArguments(method.Parameters.Select(p => SyntaxFactory.Argument(SyntaxFactory.IdentifierName(p.Name))).ToArray());

                    StatementSyntax statement;
                    if (method.ReturnType.SpecialType == SpecialType.System_Void)
                    {
                        statement = SyntaxFactory.ExpressionStatement(methodCall);
                    }
                    else
                    {
                        statement = SyntaxFactory.ReturnStatement(methodCall);
                    }

                    var methodDeclaration = SyntaxFactory.MethodDeclaration(method.ReturnType.ToTypeSyntax(), method.Name)
                        .AddModifiers(SyntaxFactory.Token(SyntaxKind.PublicKeyword), SyntaxFactory.Token(SyntaxKind.VirtualKeyword))
                        .AddParameterListParameters(method.Parameters.Select(p => SyntaxFactory.Parameter(SyntaxFactory.Identifier(p.Name)).WithType(p.Type.ToTypeSyntax())).ToArray())
                        .WithBody(SyntaxFactory.Block(statement))
                        .WithLeadingTrivia(InheritDocTrivia());

                    if (method.TypeParameters.Any())
                    {
                        methodDeclaration = methodDeclaration.AddTypeParameterListParameters(method.TypeParameters.Select(tp => SyntaxFactory.TypeParameter(tp.Name)).ToArray());

                        foreach (var tp in method.TypeParameters)
                        {
                            var clause = tp.GetTypeParameterConstraintClauses();
                            if (clause.Length != 0)
                            {
                                methodDeclaration = methodDeclaration.AddConstraintClauses(clause);
                            }
                        }
                    }

                    yield return methodDeclaration;

                }
                else if (member is IPropertySymbol property)
                {

                    yield return SyntaxFactory.PropertyDeclaration(property.Type.ToTypeSyntax(), property.Name)
                        .AddModifiers(SyntaxFactory.Token(SyntaxKind.PublicKeyword), SyntaxFactory.Token(SyntaxKind.VirtualKeyword))
                        .AddAccessorListAccessors(
                            SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration)
                                .WithBody(SyntaxFactory.Block(SyntaxFactory.ReturnStatement(SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, SyntaxFactory.IdentifierName(fieldName), SyntaxFactory.IdentifierName(property.Name))))),
                            SyntaxFactory.AccessorDeclaration(SyntaxKind.SetAccessorDeclaration)
                                .WithBody(SyntaxFactory.Block(SyntaxFactory.ExpressionStatement(SyntaxFactory.AssignmentExpression(SyntaxKind.SimpleAssignmentExpression, SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, SyntaxFactory.IdentifierName(fieldName), SyntaxFactory.IdentifierName(property.Name)), SyntaxFactory.IdentifierName("value"))))))
                        .WithLeadingTrivia(InheritDocTrivia());
                }
            }
        }
    }
}