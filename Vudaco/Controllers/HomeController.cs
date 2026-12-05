using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Vudaco.Shares.BaseRepository;
using Vudaco.Shares;
using Microsoft.AspNetCore.Authorization;
using System.Threading.Tasks;
using Vudaco.ContractFiles.Repositories;
using Vudaco.ContractFiles.Dtos;

namespace Vudaco.Controllers
{
    [ApiController]
    [AllowAnonymous]
    public class HomeController : Controller
    {
        private readonly ILogger<HomeController> _logger;
        private readonly VudacoDBContext _context;
        private readonly RedisService _redisService;
        private readonly IContractFileRepository _repoContractFile;
        private readonly IConfiguration _configuration;

        [ActivatorUtilitiesConstructor]
        public HomeController(ILogger<HomeController> logger, RedisService redisService, VudacoDBContext context, IContractFileRepository repoContractFile, IConfiguration configuration)
        {
            _logger = logger;
            _redisService = redisService;
            _context = context;
            _repoContractFile = repoContractFile;
            _configuration = configuration;
        }

        /// <summary>
        /// List users
        /// </summary>
        /// <returns></returns>
        //[HttpGet]
        //public string Get([FromQuery] int page = 1, [FromQuery] int pageSize = 50)
        //{
        //return "Chào mừng bạn đến với chúng tôi....";
        //var value = _redisService.GetAsync("jtec_hn_database_update_AsyncKTNQ");
        //return value.Result ?? "No value found in Redis";
        //}
        [HttpGet("/")]
        public IActionResult Index()
        {
            ViewData["Message"] = "Chào mừng đến Web API + View1";
            return View();
        }
        [HttpGet("/privacy")]
        public IActionResult Privacy()
        {
            return View("Privacy");
        }
        [HttpGet("/support")]
        public IActionResult Support()
        {
            return View("Support");
        }
        [HttpPost("support")]
        public async Task<IActionResult> Contact([FromBody] ContactSupportRequest request)
        {
            return Ok(new
            {
                success = true,
                message = "Support request received."
            });
        }
        [HttpGet("/vendor/contractFile")]
        public async Task<IActionResult> GetContractFiles(CancellationToken cancellationToken, [FromQuery] int page = 1, int pageSize = 50, [FromQuery] FileInfoDetailDto FileInfoDetailDto = null)
        {
            var configuredApiKey = _configuration["ContractFileApi:ApiKey"];
            if (string.IsNullOrWhiteSpace(configuredApiKey))
            {
                _logger.LogError("Contract file API key is not configured.");
                return StatusCode(503, new { message = "API key chưa được cấu hình." });
            }

            var providedApiKey = Request.Headers["X-API-Key"].ToString();
            var expectedBytes = Encoding.UTF8.GetBytes(configuredApiKey);
            var providedBytes = Encoding.UTF8.GetBytes(providedApiKey);
            if (!CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes))
            {
                return Unauthorized(new { message = "API key không hợp lệ." });
            }

            var contractFiles = await _repoContractFile.GetContractFilesAsync(FileInfoDetailDto, page, pageSize, cancellationToken);
            return Ok(contractFiles);
        }
    }
}
public class ContactSupportRequest
{
    public string FullName { get; set; }
    public string Email { get; set; }
    public string Subject { get; set; }
    public string Content { get; set; }
}
