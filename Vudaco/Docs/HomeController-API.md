# API HomeController
## Lấy danh sách thông tin file giá
**Phương thức:** `GET`  
**Đường dẫn:** `https://vudaco.io.vn/vendor/contractFile`
### Khóa truy cập
Đặt khóa trong cấu hình `ContractFileApi:ApiKey`, sau đó gửi khóa trong header:
```http
X-API-Key: s4nPOGMDqaW2jyDgQw0HXUCyexycCiMM9RahjP9svDQ
```
### Tham số
| Tên | Ý nghĩa |
| --- | --- |
| `page` | Trang cần lấy, mặc định `1`. |
| `pageSize` | Số bản ghi mỗi trang, mặc định `50`. |
| `StorageId` | Lọc theo kho. |
| `FromDate` | Ngày bắt đầu. |
| `ToDate` | Ngày kết thúc; cần gửi cùng `FromDate`. |
| `KeySearch` | Tìm theo mã file, bill hoặc tên viết tắt đối tác. |
Ngày dùng định dạng `yyyy-MM-dd`.
### Ví dụ gọi API
```text
GET /vendor/contractFile?page=1&pageSize=50&StorageId=3&FromDate=2026-01-01&ToDate=2026-01-31&KeySearch=MVNS
```
### Kết quả
Mỗi dòng dữ liệu gồm: `id`, `bill`, `file_number`, `accounting_date`, `quantity`, `abbreviation`, `storage_name`.
