using DiveCenterManager.Services;
using DiveCenterManager.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DiveCenterManager.Controllers;

[Authorize(Roles = "Admin")]
public class UsersController : Controller
{
    private readonly AppUserService _appUserService;

    public UsersController(
        AppUserService appUserService)
    {
        _appUserService = appUserService;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var users =
            await _appUserService.GetAllAsync();

        return View(users);
    }

    [HttpGet]
    public IActionResult Create()
    {
        return View(new AppUserCreateViewModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(
        AppUserCreateViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var usernameExists =
            await _appUserService.UsernameExistsAsync(
                model.Username);

        if (usernameExists)
        {
            ModelState.AddModelError(
                nameof(model.Username),
                "This username is already in use.");

            return View(model);
        }

        try
        {
            await _appUserService.CreateAsync(
                model.Username,
                model.Password,
                model.DisplayName,
                model.SystemRole);
        }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return View(model);
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var user =
            await _appUserService.GetByIdAsync(id);

        if (user is null)
        {
            return NotFound();
        }

        return View(user);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(
        AppUserEditViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var usernameExists =
            await _appUserService.UsernameExistsAsync(
                model.Username,
                model.Id);

        if (usernameExists)
        {
            ModelState.AddModelError(
                nameof(model.Username),
                "This username is already in use.");

            return View(model);
        }

        try
        {
            var updated = await _appUserService.UpdateAsync(model);

            if (!updated)
            {
                return NotFound();
            }
        }
        catch (InvalidOperationException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return View(model);
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> ResetPassword(int id)
    {
        var model =
            await _appUserService.GetResetPasswordAsync(id);

        if (model is null)
        {
            return NotFound();
        }

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(
        AppUserResetPasswordViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var success =
            await _appUserService.ResetPasswordAsync(
                model.Id,
                model.NewPassword);

        if (!success)
        {
            return NotFound();
        }

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleActive(int id)
    {
        try
        {
            var updated =
                await _appUserService.ToggleActiveStatusAsync(id);

            if (!updated)
            {
                return NotFound();
            }
        }
        catch (InvalidOperationException ex)
        {
            TempData["ErrorMessage"] = ex.Message;
        }

        return RedirectToAction(nameof(Index));
    }
}
