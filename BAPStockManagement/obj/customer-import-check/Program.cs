using BAPStockManagement.Controllers;
using BAPStockManagement.Models;
using BAPStockManagement.ViewModels.Customers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

using var context = new BAPStockContext(new DbContextOptionsBuilder<BAPStockContext>().Options);
using var file = File.OpenRead(args[0]);
var upload = new FormFile(file, 0, file.Length, "File", Path.GetFileName(args[0]));

foreach (var operation in new string?[] { "preview", null, "unknown" })
{
    var controller = new CustomersController(context)
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
    };
    var action = await controller.Import(new CustomerImportViewModel { File = upload }, operation);
    if (action is not ViewResult { Model: CustomerImportViewModel { Preview: { CustomerCount: 1182 } preview } } ||
        !controller.ModelState.IsValid ||
        !preview.Issues.Contains("26 แถว") || !preview.Issues.Contains("25 แถว") || !preview.Issues.Contains("7 รหัส"))
    {
        throw new InvalidOperationException($"Unexpected preview for {operation ?? "(omitted)"}.");
    }

    Console.WriteLine($"PASS {operation ?? "(omitted)"}: 1182 customers, no database provider configured.");
}
