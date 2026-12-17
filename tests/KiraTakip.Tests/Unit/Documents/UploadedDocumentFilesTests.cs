using KiraTakip.Web.Helpers;
using Microsoft.AspNetCore.Http;

namespace KiraTakip.Tests.Unit.Documents;

public class UploadedDocumentFilesTests
{
    [Fact]
    public async Task ReadAsync_ReadsOnlyNonEmptyDocumentFieldsWithNumericTypeId()
    {
        var files = new FormFileCollection
        {
            File("dosya_12", "a.pdf", [1, 2]),
            File("dosya_13", "bos.pdf", []),
            File("dosya_x", "b.pdf", [3]),
            File("dosya_-4", "c.pdf", [4]),
            File("avatar", "d.png", [5]),
            File("dosya_12", "tekrar.pdf", [6])
        };

        var uploads = await UploadedDocumentFiles.ReadAsync(files);

        Assert.Collection(uploads,
            first =>
            {
                Assert.Equal(12, first.DocumentTypeId);
                Assert.Equal("a.pdf", first.FileName);
                Assert.Equal("application/pdf", first.ContentType);
                Assert.Equal(new byte[] { 1, 2 }, first.Content);
            },
            second =>
            {
                Assert.Equal(12, second.DocumentTypeId);
                Assert.Equal("tekrar.pdf", second.FileName);
            });
    }

    [Fact]
    public async Task ReadAsync_RequestWithoutForm_ReturnsEmpty()
    {
        var request = new DefaultHttpContext().Request;

        Assert.Empty(await UploadedDocumentFiles.ReadAsync(request));
    }

    private static FormFile File(string name, string fileName, byte[] content)
        => new(new MemoryStream(content), 0, content.Length, name, fileName)
        {
            Headers = new HeaderDictionary(),
            ContentType = "application/pdf"
        };
}
